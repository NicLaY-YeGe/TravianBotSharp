using MainCore.Commands.Features.DodgeTroop;
using MainCore.Commands.Features.SyncAttack;
using MainCore.Tasks.Base;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using Polly.Retry;
using Timer = System.Timers.Timer;

namespace MainCore.Services
{
    [RegisterSingleton<ITimerManager, TimerManager>]
    public sealed class TimerManager : ITimerManager
    {
        private readonly Dictionary<AccountId, Timer> _timers = [];

        private bool _isShutdown = false;

        private readonly ITaskManager _taskManager;
        private readonly IRxQueue _rxQueue;
        private readonly ICustomServiceScopeFactory _serviceScopeFactory;
        private readonly ITelegramNotifier _telegramNotifier;

        private static ResiliencePropertyKey<ContextData> contextDataKey = new(nameof(ContextData));
        private readonly ResiliencePipeline<Result> _pipeline;

        public TimerManager(ITaskManager taskManager, ICustomServiceScopeFactory serviceScopeFactory, IRxQueue rxQueue, ITelegramNotifier telegramNotifier)
        {
            _taskManager = taskManager;
            _serviceScopeFactory = serviceScopeFactory;
            _rxQueue = rxQueue;
            _telegramNotifier = telegramNotifier;

            Func<OnRetryArguments<Result>, ValueTask> OnRetry = async static args =>
            {
                await Task.CompletedTask;
                if (!args.Context.Properties.TryGetValue(contextDataKey, out var contextData)) return;

                var (taskName, browser) = contextData;
                var error = args.Outcome;
                if (error.Exception is not null)
                {
                    var exception = error.Exception;
                    browser.Logger.Error(exception, "{Message}", exception.Message);
                }
                if (error.Result is not null)
                {
                    var message = string.Join(Environment.NewLine, error.Result.Reasons.Select(e => e.Message));
                    if (!string.IsNullOrEmpty(message))
                    {
                        browser.Logger.Warning("Task {TaskName} failed", taskName, message);
                        browser.Logger.Warning("{Message}", message);
                    }
                }

                browser.Logger.Warning("{TaskName} will retry after {RetryDelay} (#{AttemptNumber} times)", taskName, args.RetryDelay, args.AttemptNumber + 1);
            };

            var retryOptions = new RetryStrategyOptions<Result>()
            {
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(30),
                UseJitter = true,
                BackoffType = DelayBackoffType.Exponential,
                // 2026-12-16 (live log 10:11:59): the Pause button cancels the token, the resulting OperationCanceledException
                // was retried like a fault (an ERR with a stack trace and "will retry after 35 s"). A cancelled pipeline token is
                // the user's pause (or a logout), never a reason to retry.
                ShouldHandle = static args =>
                {
                    if (args.Outcome.Exception is OperationCanceledException && args.Context.CancellationToken.IsCancellationRequested)
                        return ValueTask.FromResult(false);
                    var retry = args.Outcome.Exception is not null || (args.Outcome.Result?.HasError<Retry>() ?? false);
                    return ValueTask.FromResult(retry);
                },
                OnRetry = OnRetry
            };

            _pipeline = new ResiliencePipelineBuilder<Result>()
                .AddRetry(retryOptions)
                .Build();
        }

        public async Task Execute(AccountId accountId)
        {
            var taskQueue = _taskManager.GetTaskQueue(accountId);

            var status = taskQueue.Status;
            LogResumeIfAny(accountId, status);
            if (status == StatusEnums.Paused)
            {
                HandleManualPause(accountId);
                return;
            }
            if (status != StatusEnums.Online) return;
            var tasks = taskQueue.Tasks;
            if (tasks.Count == 0) return;

            var now = DateTime.Now;

            // The queue is sorted by ExecuteAt, so if the head isn't due nothing is.
            if (tasks[0].ExecuteAt > now) return;

            using var scope = _serviceScopeFactory.CreateScope(accountId);

            // Account is configured to be "offline" during this hour of the day: leave the
            // browser open (if it already is) but don't start a new task. We just skip this
            // tick and try again on the next timer elapse.
            //
            // 2026-10-03 (wake window): the one exception is a time-critical send that has a
            // wake window (SendTroopsAtTimeTask) - it, its WakeUpTask and, while its window is
            // open, the login it may need are allowed through, even when they are NOT at the
            // head of the queue (normal tasks pile up in front of them during offline hours).
            // In an online hour this is exactly the old "head task, if due" rule. The pure
            // rule lives in WakeWindowRules.SelectIndex (unit tested).
            var settingService = scope.ServiceProvider.GetRequiredService<ISettingService>();
            var isOnlineHour = settingService.IsCurrentHourOnline(accountId);

            // 2026-10-19 (user decision): from 3-5 minutes before an incoming attack lands until
            // just after it, the queue is reserved for the defensive tasks so Dodge is never
            // stuck behind ordinary work; the other tasks stay queued and run after the attack.
            // The pure rule lives in AttackReservationRules (unit tested).
            var reservations = AttackReservationStore.GetActive(accountId.Value, now);

            BaseTask task;
            if (isOnlineHour)
            {
                // Always through the rule (not just while a reservation is active): a due
                // Dodge/Defend/Recall/Login/WakeUp jumps ahead of ordinary due tasks.
                var queue = tasks.ToArray();
                var reservationEntries = queue
                    .Select(t => new ReservationQueueEntry(t.ExecuteAt, IsAttackExempt(t), IsAttackPriority(t)))
                    .ToList();
                var reservedIndex = AttackReservationRules.SelectIndex(reservationEntries, now, reservations);
                if (reservedIndex < 0) return;
                task = queue[reservedIndex];
            }
            else
            {
                var snapshot = tasks.ToArray();
                var entries = snapshot
                    .Select(t => new WakeQueueEntry(t.ExecuteAt, t.BypassOnlineHours, t is LoginTask.Task, t.WakeStart, t.WakeEnd))
                    .ToList();
                var index = WakeWindowRules.SelectIndex(entries, now, isOnlineHour: false);
                if (index < 0) return;
                task = snapshot[index];

                if (reservations.Count > 0 && !IsAttackExempt(task) && AttackReservationRules.IsReserved(reservations, now)) return;
            }

            taskQueue.IsExecuting = true;
            var cts = new CancellationTokenSource();
            taskQueue.CancellationTokenSource = cts;

            task.Stage = StageEnums.Executing;
            _rxQueue.Enqueue(new TasksModified(accountId));

            var cacheExecuteTime = task.ExecuteAt;

            ///===========================================================///
            var browser = scope.ServiceProvider.GetRequiredService<IChromeBrowser>();
            var logger = browser.Logger;

            if (!browser.IsOpen)
            {
                var opened = await EnsureBrowserOpen(accountId, scope, browser, cts.Token);
                if (!opened)
                {
                    // Chrome is closed (never opened yet, closed by hand, crashed) and we
                    // couldn't relaunch it this tick - most commonly because there's no
                    // working network/proxy access right now. Don't touch the queue or pause
                    // the account: back off and let the next tick try again, so a dropped
                    // connection recovers on its own once it's back instead of requiring a
                    // manual restart (2026-08-25).
                    task.Stage = StageEnums.Waiting;
                    _rxQueue.Enqueue(new TasksModified(accountId));

                    taskQueue.IsExecuting = false;
                    cts.Dispose();
                    taskQueue.CancellationTokenSource = null;

                    var retryDelayService = scope.ServiceProvider.GetRequiredService<IDelayService>();
                    await retryDelayService.DelayTask();
                    return;
                }
            }

            var contextData = new ContextData(task.Description, browser);

            ///===========================================================///
            var context = ResilienceContextPool.Shared.Get(cts.Token);

            context.Properties.Set(contextDataKey, contextData);

            var poliResult = await _pipeline.ExecuteOutcomeAsync(
                async (ctx, state) => Outcome.FromResult(await scope.Execute(state, ctx.CancellationToken)),
                context,
                task);

            ResilienceContextPool.Shared.Return(context);
            ///===========================================================///

            // 2026-12-16 (live log 08:08:49, 08:11:08): StopCurrentTask cancels this token FIRST and sets Paused only after the
            // task's Stage is Waiting (set right below), so the status can still read Online when the Cancel result is judged
            // here. The result was then logged as a failure ("Task ... failed", "Failed to find [building at #28]", "Account
            // paused: ... ended with Cancel") and a Telegram "paused" message was sent for the user's own Pause press. The token
            // itself is the proof: only a pause/logout cancels it (a task's own time limits use linked tokens).
            var cancelledByUser = cts.IsCancellationRequested;

            task.Stage = StageEnums.Waiting;
            _rxQueue.Enqueue(new TasksModified(accountId));

            taskQueue.IsExecuting = false;

            cts.Dispose();
            taskQueue.CancellationTokenSource = null;

            if (poliResult.Exception is not null)
            {
                var ex = poliResult.Exception;

                if (ex is OperationCanceledException)
                {
                    logger.Information("Pause button is pressed");
                }
                else
                {
                    var filename = await browser.Screenshot();
                    logger.Information("Screenshot saved as {FileName}", filename);
                    logger.Warning("There is something wrong. Bot is pausing. Last exception is");
                    logger.Error(ex, "{Message}", ex.Message);

                    logger.Warning("Account paused: an unexpected error ended the task {TaskName} (see above). It stays paused until Resume is pressed.", task.Description);
                    await NotifyPaused(accountId, scope, $"Unexpected error: {ex.Message}");
                }

                // 2026-12-05: the Pause button's StopCurrentTask sets Paused itself and the view model arms the 30-minute
                // auto-resume right after; a second SetStatus from here, landing after that, would clear it again.
                if (_taskManager.GetStatus(accountId) != StatusEnums.Paused) _taskManager.SetStatus(accountId, StatusEnums.Paused);
            }

            if (poliResult.Result is not null)
            {
                var result = poliResult.Result;
                if (result.IsFailed)
                {
                    var message = string.Join(Environment.NewLine, result.Reasons.Select(e => e.Message));
                    if (!string.IsNullOrEmpty(message))
                    {
                        // 2026-11-17: a Skip that only carries planned-wait reasons ("Construction queue is full", a prerequisite
                        // in the queue) is a wait, not a failure (35 pairs of warnings in 10 h).
                        // 2026-12-07: a prerequisite that is already in the queue also returns a "missing" error for the same
                        // building (PlannedWaitRules); that pair is a wait too.
                        var plannedWait = result.HasError<Skip>()
                            && (result.Errors.OfType<NextExecuteError>().Any() || result.Errors.OfType<PlannedWaitError>().Any())
                            && PlannedWaitRules.IsQuiet(result.Errors);
                        // 2026-12-07: the Pause button stops the running task with Cancel; the account is already Paused then (and
                        // ManualPauseMemory armed), so this is the user's own action, not a failure.
                        var stoppedByPauseButton = !plannedWait
                            && result.HasError<Cancel>()
                            && !result.HasError<Stop>() && !result.HasError<Retry>()
                            && (cancelledByUser || _taskManager.GetStatus(accountId) == StatusEnums.Paused);
                        if (plannedWait)
                        {
                            var reason = string.Join("; ", result.Errors.Where(e => e is NextExecuteError or PlannedWaitError).Select(e => e.Message));
                            logger.Information("Task {TaskName} waits: {Reason}", task.Description, reason);
                        }
                        else if (stoppedByPauseButton)
                        {
                            logger.Information("Task {TaskName} was stopped by the Pause button.", task.Description);
                        }
                        else
                        {
                            logger.Warning("Task {TaskName} failed", task.Description, message);
                            logger.Warning("{Message}", message);
                        }
                    }

                    if (result.HasError<BrowserClosed>())
                    {
                        // 2026-08-25: browser died mid-task (closed manually, crashed, or the
                        // connection dropped). Don't pause the account or remove/reorder the
                        // task - leave it at the head of the queue so the next tick's
                        // browser-open check (above) relaunches Chrome and retries it
                        // automatically instead of requiring the user to notice and restart.
                        logger.Warning("Browser was closed mid-task - will reopen automatically and retry.");
                    }
                    else if (result.HasError<Stop>() || result.HasError<Retry>())
                    {
                        var filename = await browser.Screenshot();
                        logger.Information(messageTemplate: "Screenshot saved as {FileName}", filename);
                        logger.Warning("Account paused: the task {TaskName} ended with {Kind}. It stays paused until Resume is pressed.", task.Description, result.HasError<Stop>() ? "Stop" : "Retry (after the retries)");
                        await NotifyPaused(accountId, scope, message);
                        _taskManager.SetStatus(accountId, StatusEnums.Paused);
                    }
                    else if (result.HasError<Skip>())
                    {
                        if (task.ExecuteAt == cacheExecuteTime)
                        {
                            _taskManager.Remove(accountId, task);
                        }
                        else
                        {
                            _taskManager.ReOrder(accountId);
                            logger.Information("Schedule next run at {Time}", task.ExecuteAt.ToString("yyyy-MM-dd HH:mm:ss"));
                        }
                    }
                    else if (result.HasError<Cancel>() && (cancelledByUser || _taskManager.GetStatus(accountId) == StatusEnums.Paused))
                    {
                        // Already paused by the Pause button: nothing to add - a second SetStatus here would also clear the
                        // 30-minute auto-resume that the button armed (ManualPauseMemory).
                    }
                    else if (result.HasError<Cancel>())
                    {
                        logger.Warning("Account paused: the task {TaskName} ended with Cancel. It stays paused until Resume is pressed.", task.Description);
                        await NotifyPaused(accountId, scope, message);
                        _taskManager.SetStatus(accountId, StatusEnums.Paused);
                    }
                }
                else
                {
                    if (task.ExecuteAt == cacheExecuteTime)
                    {
                        _taskManager.Remove(accountId, task);
                    }
                    else
                    {
                        _taskManager.ReOrder(accountId);
                        logger.Information("Schedule next run at {Time}", task.ExecuteAt.ToString("yyyy-MM-dd HH:mm:ss"));
                    }
                }
            }

            var delayService = scope.ServiceProvider.GetRequiredService<IDelayService>();
            await delayService.DelayTask();
        }

        // Defensive + session tasks: run as soon as they are due, ahead of ordinary tasks.
        private static bool IsAttackPriority(BaseTask task) =>
            task is DodgeTroopTask.Task
                or DefendDonateTask.Task
                or RecallTroopTask.Task
                or LoginTask.Task
                or WakeUpTask.Task;

        // Tasks that may run while an attack reservation is active: the priority ones plus
        // time-critical sends that bypass offline hours.
        private static bool IsAttackExempt(BaseTask task) => IsAttackPriority(task) || task.BypassOnlineHours;

        // Chrome can end up closed for reasons outside the bot's control - the user closes it
        // by accident, it crashes, or this is simply the first task ever run for the account.
        // Called before running the next queued task (see Execute) so it gets relaunched
        // automatically instead of failing against a dead/missing driver. GetValidAccessCommand
        // already checks connectivity through the account's proxy as part of picking an access,
        // so a dropped network surfaces here as "no working access yet" rather than a launch
        // failure - either way we just report false and let the caller back off and retry on
        // the next tick, no upper limit (2026-08-25).
        // 2026-11-14 (live 13:25-15:54: 6163 reopen attempts, one every 1.4 s, for 2.5 hours - the Playwright driver was dead
        // and nothing told the user): the attempts now slow down after the third failure in a row (5 s more per attempt,
        // 60 s at most) and the user gets ONE Telegram message after 10 failures in a row (NotifyOnPause) and another
        // after 100.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> ReopenFailures = new();

        private async Task<bool> EnsureBrowserOpen(AccountId accountId, IServiceScope scope, IChromeBrowser browser, CancellationToken cancellationToken)
        {
            var getAccessQuery = scope.ServiceProvider.GetRequiredService<GetValidAccessCommand.Handler>();
            var openBrowserCommand = scope.ServiceProvider.GetRequiredService<OpenBrowserCommand.Handler>();

            var accessResult = await getAccessQuery.HandleAsync(new(accountId), cancellationToken);
            if (accessResult.IsFailed)
            {
                var message = string.Join(' ', accessResult.Errors.Select(e => e.Message));
                browser.Logger.Warning("Browser is closed and no working access is available yet ({Message}), will keep trying.", message);
                return false;
            }

            try
            {
                await openBrowserCommand.HandleAsync(new(accountId, accessResult.Value), cancellationToken);
                browser.Logger.Information("Browser was closed - reopened it automatically.");
                ReopenFailures.TryRemove(accountId.Value, out _);
                return true;
            }
            catch (Exception ex)
            {
                var failures = ReopenFailures.AddOrUpdate(accountId.Value, 1, (_, n) => n + 1);
                browser.Logger.Warning(
                    "Could not reopen browser yet ({Type}: {Message}{Inner}), attempt {Attempt} in a row, will keep trying.",
                    ex.GetType().Name, FirstLineOf(ex.Message), ex.InnerException is null ? "" : $" <- {ex.InnerException.GetType().Name}: {FirstLineOf(ex.InnerException.Message)}", failures);

                if (failures == 10 || failures == 100)
                {
                    await NotifyText(accountId, $"\u26A0 {accountId}: browser cannot be reopened ({failures} attempts in a row: {FirstLineOf(ex.Message)}). The bot is not working until it is restarted.");
                }

                if (failures > 3)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 5 * (failures - 3))), cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        // the pause button: the caller notices it on the next tick
                    }
                }
                return false;
            }
        }

        private static string FirstLineOf(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var index = text.IndexOfAny(['\r', '\n']);
            return index < 0 ? text : text[..index];
        }

        private async Task NotifyText(AccountId accountId, string text)
        {
            try
            {
                var setting = _telegramNotifier.Get(accountId);
                if (!setting.NotifyOnPause) return;
                await _telegramNotifier.NotifyAsync(accountId, text);
            }
            catch
            {
                // notification is best-effort, never let it break the bot loop
            }
        }

        private async Task NotifyPaused(AccountId accountId, IServiceScope scope, string reason)
        {
            try
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var setting = _telegramNotifier.Get(accountId);
                if (!setting.NotifyOnPause) return;

                var username = context.Accounts.FirstOrDefault(x => x.Id == accountId.Value)?.Username ?? $"{accountId}";
                var text = string.IsNullOrWhiteSpace(reason)
                    ? $"\u26D4 {username} duraklatildi, kontrol gerekiyor."
                    : $"\u26D4 {username} duraklatildi: {reason}";

                await _telegramNotifier.NotifyAsync(accountId, text);
            }
            catch
            {
                // notification is best-effort, never let it break the bot loop
            }
        }

        // 2026-12-16: pressing Resume left no line in the log (the 08:08-08:11 and 10:05-10:26 pauses could only be read from
        // the tasks that started again). The auto-resume after 30 minutes already logs its own line, so it is skipped here.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, StatusEnums> _lastSeenStatus = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _autoResumed = new();

        private void LogResumeIfAny(AccountId accountId, StatusEnums status)
        {
            var had = _lastSeenStatus.TryGetValue(accountId.Value, out var before);
            _lastSeenStatus[accountId.Value] = status;
            if (!had || before != StatusEnums.Paused || status != StatusEnums.Online) return;
            if (_autoResumed.TryRemove(accountId.Value, out _)) return;

            using var scope = _serviceScopeFactory.CreateScope(accountId);
            scope.ServiceProvider.GetRequiredService<IChromeBrowser>().Logger.Information("Account resumed (Resume button).");
        }

        // 2026-12-05: while the account is Paused the loop still ticks; this is where a pause made with the Pause button is
        // written to the account's log (it used to leave no line at all when no task was running) and, 30 minutes later,
        // ended. Pauses caused by an error never have an entry (see ManualPauseMemory), so they are not touched here.
        private void HandleManualPause(AccountId accountId)
        {
            if (!ManualPauseMemory.IsArmed(accountId)) return;

            var now = DateTime.Now;
            var due = ManualPauseMemory.IsDue(accountId, now);
            var announce = ManualPauseMemory.TryTakeAnnouncement(accountId, out var resumeAt);
            if (!due && !announce) return;

            using var scope = _serviceScopeFactory.CreateScope(accountId);
            var logger = scope.ServiceProvider.GetRequiredService<IChromeBrowser>().Logger;
            if (announce && !due)
            {
                logger.Information("Account paused by the user (Pause button). It resumes by itself at {Time} ({Minutes} min); press Resume to continue earlier.", resumeAt.ToString("HH:mm:ss"), ManualPauseMemory.ResumeAfterMinutes);
            }
            if (due)
            {
                logger.Information("The manual pause is over ({Minutes} min) - resuming the account.", ManualPauseMemory.ResumeAfterMinutes);
                _autoResumed[accountId.Value] = true;
                _taskManager.SetStatus(accountId, StatusEnums.Online);
            }
        }

        // The task that was running (if any) stays where it is; the queue is released and the account paused.
        private void HandleLoopFailure(AccountId accountId, Exception ex)
        {
            if (ex is OperationCanceledException)
            {
                // the user's pause button reaching a call outside the pipeline
                try { _taskManager.SetStatus(accountId, StatusEnums.Paused); } catch { /* best effort */ }
                return;
            }

            CrashLog.Write($"TimerManager loop of account {accountId} failed", ex, closeLog: false);
            try
            {
                var queue = _taskManager.GetTaskQueue(accountId);
                foreach (var queued in queue.Tasks.Where(x => x.Stage == StageEnums.Executing)) queued.Stage = StageEnums.Waiting;
                queue.IsExecuting = false;
                queue.CancellationTokenSource = null;
                _taskManager.SetStatus(accountId, StatusEnums.Paused);
                _rxQueue.Enqueue(new TasksModified(accountId));
            }
            catch (Exception inner)
            {
                CrashLog.Write($"TimerManager could not release the queue of account {accountId}", inner, closeLog: false);
            }
        }

        public void Shutdown()
        {
            _isShutdown = true;
            foreach (var timer in _timers.Values)
            {
                timer.Dispose();
            }
        }

        public void Start(AccountId accountId)
        {
            if (!_timers.ContainsKey(accountId))
            {
                var timer = new Timer(100) { AutoReset = false };
                timer.Elapsed += async (sender, e) =>
                {
                    if (_isShutdown) return;

                    // 2026-11-14: this is an async event handler - an exception that left Execute (database, online-hours
                    // check, a delay) used to end the account's loop for good or take the whole process down (CLAUDE.md
                    // rule 19 area; TODO P2 "TimerManager.Start Elapsed handler has no try/catch"). Now it is written to
                    // the log, the account is paused (so a permanent fault does not spin at 10 ticks/s) and the loop lives on.
                    try
                    {
                        await Execute(accountId);
                    }
                    catch (Exception ex)
                    {
                        HandleLoopFailure(accountId, ex);
                    }
                    finally
                    {
                        if (!_isShutdown) timer.Start();
                    }
                };

                _timers.Add(accountId, timer);
                timer.Start();
            }
        }

        public record ContextData(string TaskName, IChromeBrowser Browser);
    }
}