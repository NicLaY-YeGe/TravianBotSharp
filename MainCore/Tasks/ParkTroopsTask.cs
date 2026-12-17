using MainCore.Commands.Features.DodgeTroop;
using MainCore.Commands.Features.ParkTroops;
using MainCore.Enums;
using MainCore.Models;
using MainCore.Tasks.Base;
using SendTroopsCommand = MainCore.Commands.Features.SyncAttack.SendTroopsCommand;

namespace MainCore.Tasks
{
    // 2026-12-06, user request: "before the bot goes to sleep, or 10-20 minutes before the offline hours start, send the
    // troops I ticked in this village to the unoccupied oasis whose coordinate I gave".
    //
    // The bot goes away in two ways, and the task looks at both:
    //   - SleepTask: its ExecuteAt in the task list IS the moment the browser is closed (NextExecuteSleepTaskCommand sets it
    //     to "now + work time" after every wake-up);
    //   - offline hours: the next hour of OnlineHoursMask that is not ticked (OnlineHoursRules).
    // The earlier one is the "away" moment. One random lead (ParkTroopsLeadMin/MaxMinutes, default 10-20) is picked for it, and
    // the troops of the ticked slots are sent as a RAID (what Oasis scout already sends to oases) at away - lead. A raid on an
    // empty oasis fights nothing and walks home by itself, so the village stands empty while nobody is watching. The
    // task never recalls them.
    //
    // Rules that apply (CLAUDE.md):
    //   4/16  secondary task: every failure is "look again later" with ExecuteAt moved first, never Retry/Stop (Stop only for
    //         a dead browser, which the behaviors handle); the whole run has a hard time budget.
    //   19    the queue does not call CanStart: the handler re-checks its own switch and returns Ok without touching
    //         ExecuteAt (= the task is dropped) when it was switched off.
    //   25    the precondition (a usable setting) is checked here, not only in CanStart.
    //   27    a village under attack is left to Dodge / Defend.
    //   7     the village lookup carries the AccountId.
    [Handler]
    public static partial class ParkTroopsTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Park troops";

            public override bool CanStart(AppDbContext context)
            {
                var enabled = context.BooleanByName(VillageId, VillageSettingEnums.ParkTroopsEnable);
                if (!enabled) return false;

                var mask = context.ByName(VillageId, VillageSettingEnums.ParkTroopsSlotsMask);
                var x = context.ByName(VillageId, VillageSettingEnums.ParkTroopsTargetX);
                var y = context.ByName(VillageId, VillageSettingEnums.ParkTroopsTargetY);
                return ParkTroopsRules.IsConfigured(true, mask, x, y);
            }
        }

        // Send troops page (about 3 s) + form + confirm (about 5 s) with generous margins; the navigation has its own limit
        // inside (rule 15/22: no 180 s waits on routine work).
        private const int BudgetSeconds = 150;
        private const int NavigationTimeoutSeconds = 45;
        private const int SendTimeoutSeconds = 60;

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ITaskManager taskManager,
            ISettingService settingService,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var now = DateTime.Now;
            var villageId = task.VillageId;

            // Rule 19: switched off while the task waited in the queue. ExecuteAt stays as it is, so the task is removed.
            if (!context.BooleanByName(villageId, VillageSettingEnums.ParkTroopsEnable))
            {
                ParkTroopsMemory.Clear(villageId.Value);
                return Result.Ok();
            }

            var slotsMask = context.ByName(villageId, VillageSettingEnums.ParkTroopsSlotsMask);
            var targetX = context.ByName(villageId, VillageSettingEnums.ParkTroopsTargetX);
            var targetY = context.ByName(villageId, VillageSettingEnums.ParkTroopsTargetY);
            if (!ParkTroopsRules.IsConfigured(true, slotsMask, targetX, targetY))
            {
                task.ExecuteAt = now.AddMinutes(ParkTroopsRules.MisconfiguredRecheckMinutes);
                logger.Warning(
                    "Park troops in {VillageId}: tick at least one troop type and give the oasis coordinate (0|0 counts as not given) - looking again at {Time:HH:mm}.",
                    villageId, task.ExecuteAt);
                return Result.Ok();
            }

            // ---- when does the bot go away next? ----
            var sleepAt = FindSleepStart(taskManager, task.AccountId);
            var onlineMask = settingService.ByName(task.AccountId, AccountSettingEnums.OnlineHoursMask);
            var away = ParkTroopsRules.NextAway(sleepAt, onlineMask, now);
            if (away is null)
            {
                task.ExecuteAt = now.AddMinutes(ParkTroopsRules.IdleRecheckMinutes);
                return Result.Ok();
            }

            var awayAt = away.Value.At;
            var awayText = away.Value.Kind == ParkTroopsRules.AwayKind.Sleep ? "sleep" : "offline hours";

            var state = ParkTroopsMemory.Get(villageId.Value);
            if (state is null || !ParkTroopsRules.SameAway(state.AwayAt, awayAt))
            {
                var leadMin = context.ByName(villageId, VillageSettingEnums.ParkTroopsLeadMinMinutes);
                var leadMax = context.ByName(villageId, VillageSettingEnums.ParkTroopsLeadMaxMinutes);
                var lead = ParkTroopsRules.PickLeadMinutes(leadMin, leadMax, Random.Shared);
                var holdMin = context.ByName(villageId, VillageSettingEnums.ParkTroopsOasisHoldMinMinutes);
                var holdMax = context.ByName(villageId, VillageSettingEnums.ParkTroopsOasisHoldMaxMinutes);
                var hold = ParkTroopsRules.PickHoldMinutes(holdMin, holdMax, Random.Shared);
                state = new ParkTroopsMemory.State(awayAt, lead, hold, 0, false);
                ParkTroopsMemory.Set(villageId.Value, state);
                logger.Information(
                    "Park troops in {VillageId}: the bot goes away ({Kind}) at {AwayAt:yyyy-MM-dd HH:mm} - troops go to ({X}|{Y}) {Lead} min before, at {SendAt:HH:mm}; Oasis scout is held from {HoldFrom:HH:mm}.",
                    villageId, awayText, awayAt, targetX, targetY, lead, awayAt.AddMinutes(-lead), awayAt.AddMinutes(-lead - hold));
            }

            if (state.Done)
            {
                task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);
                return Result.Ok();
            }

            var decision = ParkTroopsRules.Decide(awayAt, state.LeadMinutes, now);
            switch (decision.Step)
            {
                case ParkTroopsRules.Step.WaitUntil:
                    task.ExecuteAt = ParkTroopsRules.WaitTarget(decision.SendFrom, now);
                    return Result.Ok();

                case ParkTroopsRules.Step.TooLate:
                    ParkTroopsMemory.Set(villageId.Value, state with { Done = true });
                    task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);
                    logger.Information(
                        "Park troops in {VillageId}: only {Seconds}s are left before the bot goes away ({Kind} at {AwayAt:HH:mm}) - too late for this time.",
                        villageId, (int)(awayAt - now).TotalSeconds, awayText, awayAt);
                    return Result.Ok();
            }

            // ---- time to send ----
            var underAttack = context.Villages
                .Where(x => x.AccountId == task.AccountId.Value && x.Id == villageId.Value)
                .Select(x => x.IsUnderAttack)
                .FirstOrDefault();
            if (underAttack)
            {
                // Dodge / Defend own the troops while the village is attacked (rule 27).
                ParkTroopsMemory.Set(villageId.Value, state with { Done = true });
                task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);
                logger.Information("Park troops in {VillageId}: the village is under attack - Dodge / Defend handle the troops, nothing parked this time.", villageId);
                return Result.Ok();
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(BudgetSeconds));

            Outcome outcome;
            try
            {
                outcome = await TrySendAsync(
                    villageId, ParkTroopsRules.SelectedSlots(slotsMask), targetX, targetY,
                    browser, toSendTroopsPageCommand, sendTroopsCommand, deadline.Token);
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested) return Cancel.Error;
                outcome = Outcome.Failure($"no answer within {BudgetSeconds}s", null);
            }

            // A user pause stays a pause; a dead browser is the behaviors' business (the task stays where it is and runs
            // again once the browser is back).
            if (cancellationToken.IsCancellationRequested) return Cancel.Error;
            if (outcome.Hard is { } hard) return hard;

            now = DateTime.Now;
            if (outcome.Kind == OutcomeKind.Sent)
            {
                ParkTroopsMemory.Set(villageId.Value, state with { Done = true });
                task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);

                var back = outcome.Arrival is { } arrival
                    ? $", the raid arrives {arrival:HH:mm:ss}, the troops are back about {ParkTroopsRules.ReturnEstimate(now, arrival):HH:mm}"
                    : string.Empty;
                logger.Information(
                    "Park troops in {VillageId}: sent {Count} troop type(s) to ({X}|{Y}) before the bot goes away ({Kind} at {AwayAt:HH:mm}){Back}.",
                    villageId, outcome.TroopTypes, targetX, targetY, awayText, awayAt, back);

                // 2026-12-15: the troops cannot be recalled; say so when they are still out after the bot works again.
                if (outcome.Arrival is { } arrivalAt && away.Value.Kind == ParkTroopsRules.AwayKind.OfflineHours)
                {
                    var backAt = ParkTroopsRules.ReturnEstimate(now, arrivalAt);
                    var onlineAgain = MainCore.Commands.Features.Scheduling.OnlineHoursRules.NextOnlineStart(onlineMask, awayAt);
                    if (ParkTroopsRules.LateBy(backAt, onlineAgain) is { } late)
                    {
                        logger.Warning(
                            "Park troops in {VillageId}: the troops are back about {Back:HH:mm}, {Late} h {LateMin} min after the bot is online again ({Online:HH:mm}) - they are away all that time (a raid cannot be recalled). A nearer oasis or fewer slow troop types shortens the trip.",
                            villageId, backAt, (int)late.TotalHours, late.Minutes, onlineAgain);
                    }
                }

                return Result.Ok();
            }

            if (outcome.Kind == OutcomeKind.NothingAtHome)
            {
                ParkTroopsMemory.Set(villageId.Value, state with { Done = true });
                task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);
                logger.Information("Park troops in {VillageId}: none of the ticked troop types is at home - nothing to send this time.", villageId);
                return Result.Ok();
            }

            // Failure: try again a little later while there is time (rule 4/16: ExecuteAt is moved first, never Retry/Stop).
            var attempts = state.Attempts + 1;
            if (attempts == 1) await PageDump.SaveAsync(browser, logger, $"park-troops-failed-{villageId.Value}");

            if (ParkTroopsRules.CanRetry(attempts, awayAt, now))
            {
                ParkTroopsMemory.Set(villageId.Value, state with { Attempts = attempts });
                task.ExecuteAt = now.AddMinutes(ParkTroopsRules.RetryMinutes);
                logger.Warning(
                    "Park troops in {VillageId}: the send to ({X}|{Y}) failed ({Reason}), try {Attempt} of {Max} - looking again at {Time:HH:mm:ss}.",
                    villageId, targetX, targetY, outcome.Reason, attempts, ParkTroopsRules.MaxAttempts, task.ExecuteAt);
            }
            else
            {
                ParkTroopsMemory.Set(villageId.Value, state with { Attempts = attempts, Done = true });
                task.ExecuteAt = ParkTroopsRules.NextRunAfterDone(awayAt, now);
                logger.Warning(
                    "Park troops in {VillageId}: giving up for this time, the send to ({X}|{Y}) failed ({Reason}) and the bot goes away at {AwayAt:HH:mm}.",
                    villageId, targetX, targetY, outcome.Reason, awayAt);
            }
            return Result.Ok();
        }

        // The Sleep task's ExecuteAt is the moment the sleep starts. A read racing with the queue is just "ask again later".
        private static DateTime? FindSleepStart(ITaskManager taskManager, AccountId accountId)
        {
            try
            {
                var sleepTask = taskManager.GetTaskList(accountId).ToArray().OfType<SleepTask.Task>().FirstOrDefault();
                return sleepTask?.ExecuteAt;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private enum OutcomeKind
        {
            Sent,
            NothingAtHome,
            Failed,
        }

        private sealed record Outcome(OutcomeKind Kind, string Reason, int TroopTypes, DateTime? Arrival, Result? Hard)
        {
            public static Outcome Success(int troopTypes, DateTime? arrival) => new(OutcomeKind.Sent, string.Empty, troopTypes, arrival, null);
            public static Outcome Nothing() => new(OutcomeKind.NothingAtHome, string.Empty, 0, null, null);
            public static Outcome Failure(string reason, Result? hard) => new(OutcomeKind.Failed, reason, 0, null, hard);
        }

        private static string Reasons(FluentResults.ResultBase result)
        {
            var messages = result.Reasons.Select(x => x.Message).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            return messages.Count == 0 ? "no reason given" : string.Join(" | ", messages);
        }

        private static async Task<Outcome> TrySendAsync(
            VillageId villageId,
            List<int> slots,
            int x,
            int y,
            IChromeBrowser browser,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            CancellationToken cancellationToken)
        {
            // The Send troops page gets its own limit (rule 15/22), like Oasis scout.
            using var navigationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            navigationCts.CancelAfter(TimeSpan.FromSeconds(NavigationTimeoutSeconds));
            Result toPage;
            try
            {
                toPage = await toSendTroopsPageCommand.HandleAsync(new(villageId), navigationCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Outcome.Failure($"opening the Send troops page took longer than {NavigationTimeoutSeconds}s", null);
            }

            if (toPage.IsFailed)
            {
                if (toPage.HasError<BrowserClosed>()) return Outcome.Failure(Reasons(toPage), toPage);
                if (navigationCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    return Outcome.Failure($"opening the Send troops page took longer than {NavigationTimeoutSeconds}s", null);
                if (toPage.HasError<MissingBuilding>()) return Outcome.Failure("the village has no Rally Point", null);
                return Outcome.Failure(Reasons(toPage), null);
            }

            var amounts = ParkTroopsRules.TroopAmounts(slots, slot => RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, slot));
            if (amounts.Count == 0) return Outcome.Nothing();

            var send = await sendTroopsCommand.HandleAsync(
                new(villageId, x, y, RallyPointEventTypeEnums.AttackRaid, amounts, Confirm: true, TimeoutSeconds: SendTimeoutSeconds),
                cancellationToken);
            if (send.IsFailed)
            {
                if (send.HasError<BrowserClosed>()) return Outcome.Failure(Reasons(send), Result.Fail(send.Errors));

                // SendTroopsCommand answers with Retry (not enough troops after all) or Stop (confirm page never reached);
                // for this secondary task both only mean "look again" (rule 4).
                return Outcome.Failure(Reasons(send), null);
            }

            return Outcome.Success(amounts.Count, send.Value);
        }
    }
}
