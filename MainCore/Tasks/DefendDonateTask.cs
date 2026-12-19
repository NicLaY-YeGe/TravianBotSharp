using MainCore.Commands.Features.DefendDonate;
using MainCore.Commands.Features.DodgeTroop;
using MainCore.Enums;
using MainCore.Parsers;
using MainCore.Services;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // Reworked again 2026-10-22 per explicit user decision (history: 09-27 train + donate to the
    // alliance, which hung 180 s on the Alliance Bonus page and pushed Dodge past impact; 10-19 train
    // + send the rest to another own village by Marketplace, which in 3 live attacks never ran
    // because "No free merchants" - CHANGELOG.md). The "Donate" in the name is historical no more:
    // donating is back, the village setting / task class keep their names so saved settings and the
    // dispatch in CustomServiceScopeFactory stay valid.
    //
    // Behaviour, ONCE per incoming attack, right when the attack is seen:
    //   1. train the tribe's cheapest troop (T1 infantry, Barracks) with the village's whole stock;
    //   2. donate EVERYTHING that is left to the alliance's Recruitment (troop production) bonus
    //      (DonateAllianceBonusCommand). If the daily donation limit is used up the rest simply stays
    //      in the village - no merchant fallback (user decision);
    //   3. never run again for this attack, whatever the outcome (DefendAttackMemory).
    // Top priority is that Dodge still works: the whole sequence runs under a hard time budget
    // that ends before Dodge's send moment, the donation has its own cap on top of that, and every
    // failure is Skip (never Retry/Stop, which would hold the single-threaded queue or pause the
    // account - CLAUDE.md 2l).
    [Handler]
    public static partial class DefendDonateTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Defend: train + donate";

            // 2026-10-24: two passes per movement. Pass 1 runs when the movement is first seen (possibly
            // hours before impact); pass 2 is the SAME task instance rescheduled to SecondPassLeadSeconds
            // before impact (Dodge's self-reschedule pattern), so what was produced meanwhile is spent too.
            // 2026-11-26: pass 3 = FINAL pass shortly before Dodge's send moment (DefendPassRules); it also runs when pass 2
            // does not exist because the attack was seen less than 15 min before impact.
            public int Pass { get; private set; } = 1;

            public void SchedulePass(int pass, DateTime executeAt)
            {
                Pass = pass;
                ExecuteAt = executeAt;
            }

            public override bool CanStart(AppDbContext context)
            {
                var enabled = context.BooleanByName(VillageId, VillageSettingEnums.DefendDonateEnable);
                if (!enabled) return false;

                // Already handled for the attack that is on its way: do not queue it again.
                if (DefendAttackMemory.IsHandled(VillageId.Value, DateTime.Now)) return false;

                var village = context.Villages.FirstOrDefault(x => x.Id == VillageId.Value);
                return village is not null && village.IsUnderAttack;
            }
        }

        // The attack counts as handled until this long after its impact.
        private const int HandledGraceSeconds = 90;

        // Own cap for the donation step (it is the last step, so it can only ever eat its own time).
        // The 2026-09-27 version hung 180 s here.
        private const int DonationTimeoutSeconds = 60;

        // Pass timing (pass 2 = 15 min before impact, user decision 2026-10-24; pass 3 = final pass): DefendPassRules.

        // Unreadable-resource page dump: at most once per this long (the cause is not known yet).
        private static readonly TimeSpan UnreadableDumpInterval = TimeSpan.FromMinutes(60);
        private static DateTime _lastUnreadableDump = DateTime.MinValue;

        // Amount passed for a resource whose value could not be read (the donation command caps it at the page maximum).
        private const long AskForAllAmount = 1_000_000_000;

        // 2026-11-04: no Rally Point in the village (razed by an earlier attack) = no impact time to read. Defend still
        // trains and donates, once, under this fixed budget, and the village counts as handled for this long so the
        // "newly flagged" re-queue does not start it again and again.
        private const int NoRallyPointBudgetSeconds = 120;
        private const int NoRallyPointHandledMinutes = 20;

        // Seconds kept free before impact when Dodge is off.
        private const int ReserveBeforeImpactSeconds = 15;

        // Extra gap kept before Dodge's send moment (Dodge send lead + this) when Dodge is on.
        private const int DodgeMarginSeconds = 15;

        // Below this budget the sequence is not even started: it cannot finish, and the time
        // belongs to Dodge. Rough estimate (Barracks nav+train ~10-15 s, Marketplace nav+send
        // ~15-20 s), not yet measured live - re-tune from logs.
        private const int MinimumActionTimeSeconds = 25;

        // 2026-10-19: a secondary job racing an attack. A Retry/Stop result would make the timer
        // re-run it and, after 3 retries, pause the whole account - and every Retry holds the
        // single-threaded queue (CLAUDE.md 2l). Any failure here is logged and skipped.
        private static Result DefendFailed(IEnumerable<IError> errors, ILogger logger)
        {
            logger.Warning("Defend step failed, skipping so Dodge is not blocked: {Errors}",
                string.Join(" | ", errors.Select(e => e.Message)));
            return Skip.Error.WithErrors(errors);
        }

        // A user pause (the task's own token) must still surface as Cancel; everything else,
        // including the budget running out, is a plain Skip.
        private static Result Abort(CancellationToken pauseToken, IEnumerable<IError> errors, ILogger logger)
        {
            if (pauseToken.IsCancellationRequested) return Cancel.Error;
            return DefendFailed(errors, logger);
        }

        // Seconds the sequence may use: it has to be over before Dodge's send moment.
        private static int GetBudgetSeconds(AppDbContext context, VillageId villageId, int attackSeconds, bool dodgeWillRun)
        {
            var reserve = ReserveBeforeImpactSeconds;
            if (dodgeWillRun)
            {
                var dodgeLead = context.ByName(villageId, VillageSettingEnums.DodgeSendSecondsBeforeImpact);
                if (dodgeLead <= 0) dodgeLead = 30;
                reserve = dodgeLead + DodgeMarginSeconds;
            }
            return attackSeconds - reserve;
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ToRallyPointOverviewCommand.Handler toOverviewCommand,
            TrainCheapestTroopCommand.Handler trainCheapestTroopCommand,
            DonateAllianceBonusCommand.Handler donateAllianceBonusCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var overviewResult = await toOverviewCommand.HandleAsync(new(task.VillageId), cancellationToken);
            if (overviewResult.IsFailed)
            {
                if (overviewResult.HasError<MissingBuilding>())
                {
                    // 2026-11-04 (live log + screenshots): 37539 lost its Rally Point to catapults. The old code skipped here,
                    // so a village that was being razed got no training and no donation at all. The impact time cannot be
                    // read without it, but both steps do not need it: run them once, under a fixed budget.
                    logger.Warning(
                        "No rally point in {VillageId}, cannot read the incoming attack - defending anyway (one pass, fixed budget {Budget}s).",
                        task.VillageId, NoRallyPointBudgetSeconds);
                    var started = DateTime.Now;
                    DefendAttackMemory.MarkHandled(task.VillageId.Value, started.AddMinutes(NoRallyPointHandledMinutes), started);
                    AttackWakeWindow.ReleaseReservation(task.AccountId, task.VillageId);

                    var noRallyResult = await RunWithBudgetAsync(
                        task, context, browser, trainCheapestTroopCommand, donateAllianceBonusCommand,
                        NoRallyPointBudgetSeconds, logger, cancellationToken);
                    return noRallyResult;
                }
                return overviewResult;
            }

            // 2026-10-23: Defend reacts to attacks AND raids (both hit the stock and the garrison).
            var movements = RallyPointOverviewParser.GetIncomingMovements(browser.Html);
            var first = movements.OrderBy(x => x.Seconds).FirstOrDefault();
            if (first is null)
            {
                // No incoming attack or raid showing right now (already landed, resolved, or the
                // IsUnderAttack flag was stale) - nothing to do, and nothing marked as handled.
                // Logged instead of skipping silently (2026-10-22 log: 14 silent skips).
                AttackWakeWindow.ReleaseReservation(task.AccountId, task.VillageId);
                await IncomingMovementDiagnostics.ReportNothingToDoAsync(browser, logger, task.VillageId, "Defend", movements);
                return Skip.Error;
            }
            var attackSeconds = (int?)first.Seconds;

            // 2026-10-19: the 3-5 minutes before impact belong to the defensive tasks.
            AttackWakeWindow.Reserve(task.AccountId, task.VillageId, attackSeconds.Value, logger);

            // From here on this attack is handled - success, failure or skip alike.
            var now = DateTime.Now;
            DefendAttackMemory.MarkHandled(task.VillageId.Value, now.AddSeconds(attackSeconds.Value + HandledGraceSeconds), now);
            var impactAt = now.AddSeconds(attackSeconds.Value);

            // Dodge only holds its send moment for this movement if it will actually react to it.
            var dodgeWillRun = context.BooleanByName(task.VillageId, VillageSettingEnums.DodgeEnable)
                && (first.Kind == RallyPointOverviewParser.IncomingKind.Attack
                    || context.BooleanByName(task.VillageId, VillageSettingEnums.DodgeRaidEnable));
            var budgetSeconds = GetBudgetSeconds(context, task.VillageId, attackSeconds.Value, dodgeWillRun);
            if (budgetSeconds < MinimumActionTimeSeconds)
            {
                logger.Warning(
                    "Incoming {Kind} on {VillageId} lands in {Seconds}s - only {Budget}s would be left before Dodge, skipping defend so Dodge is not blocked.",
                    first.Kind.ToString().ToLowerInvariant(), task.VillageId, attackSeconds.Value, budgetSeconds);
                return Skip.Error;
            }

            logger.Information(
                "Incoming {Kind} on {VillageId} lands in {Seconds}s - defending now (pass {Pass}, budget {Budget}s).",
                first.Kind.ToString().ToLowerInvariant(), task.VillageId, attackSeconds.Value, task.Pass, budgetSeconds);

            var result = await RunWithBudgetAsync(
                task, context, browser, trainCheapestTroopCommand, donateAllianceBonusCommand,
                budgetSeconds, logger, cancellationToken);

            // A user pause must surface untouched.
            if (cancellationToken.IsCancellationRequested) return result;

            // A pass is done (whatever its outcome): come back for the next one (DefendPassRules: 15 min before impact,
            // then the final pass just before Dodge's send moment). The task simply stays in the queue with a new
            // ExecuteAt (same as Dodge's wait-for-send-moment).
            var dodgeLead = context.ByName(task.VillageId, VillageSettingEnums.DodgeSendSecondsBeforeImpact);
            var next = DefendPassRules.Next(task.Pass, DateTime.Now, impactAt, DefendPassRules.FinalPassLeadSeconds(dodgeWillRun, dodgeLead));
            if (next is not null)
            {
                task.SchedulePass(next.Value.Pass, next.Value.At);
                logger.Information("Defend in {VillageId}: pass {Pass} ({Kind}) scheduled for {At:HH:mm:ss}, {Lead}s before impact.",
                    task.VillageId, next.Value.Pass, next.Value.Pass == 3 ? "final: train + donate what arrived meanwhile" : "train + donate what was produced meanwhile",
                    next.Value.At, (int)(impactAt - next.Value.At).TotalSeconds);
                return Result.Ok();
            }

            return result;
        }

        // The sequence (train, read the stock, donate) under a hard time budget. Running out of it is a plain Skip;
        // a user pause still surfaces as Cancel.
        private static async ValueTask<Result> RunWithBudgetAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            TrainCheapestTroopCommand.Handler trainCheapestTroopCommand,
            DonateAllianceBonusCommand.Handler donateAllianceBonusCommand,
            int budgetSeconds,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromSeconds(budgetSeconds));

            try
            {
                return await RunAsync(
                    task, context, browser,
                    trainCheapestTroopCommand, donateAllianceBonusCommand,
                    logger, budget.Token, cancellationToken);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                logger.Warning("Defend ran out of its {Budget}s budget in {VillageId}, stopping so Dodge is not blocked.", budgetSeconds, task.VillageId);
                return Skip.Error;
            }
        }

        // 2026-11-04: Wood read -1 on EVERY defend (9+ live defends, 5 page dumps) although #l1 is in the saved page and has
        // the same markup as the other three resources, whose numbers parse fine. The four values used to be read with four
        // separate browser.Html calls, each re-reading the live DOM; wood is always the first, taken right after the training
        // POST while the page is still being replaced, the other three a moment later. Wait (max 5 s) until all four resource
        // nodes can be read and take every value from that one snapshot.
        private const int ResourceBarWaitMs = 5000;

        private static async ValueTask<HtmlDocument> ReadResourceBarAsync(IChromeBrowser browser, CancellationToken token)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(ResourceBarWaitMs);
            HtmlDocument? last = null;
            while (true)
            {
                try
                {
                    var html = browser.Html;
                    last = html;
                    if (StorageParser.GetWood(html) >= 0
                        && StorageParser.GetClay(html) >= 0
                        && StorageParser.GetIron(html) >= 0
                        && StorageParser.GetCrop(html) >= 0)
                    {
                        return html;
                    }
                }
                catch (BrowserException)
                {
                    // a navigation is in flight: try again below
                }

                if (DateTime.UtcNow >= deadline) break;
                try { await System.Threading.Tasks.Task.Delay(250, token); }
                catch (OperationCanceledException) { break; }
            }

            return last ?? browser.Html;
        }

        private static async ValueTask<Result> RunAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            TrainCheapestTroopCommand.Handler trainCheapestTroopCommand,
            DonateAllianceBonusCommand.Handler donateAllianceBonusCommand,
            ILogger logger,
            CancellationToken token,
            CancellationToken pauseToken)
        {
            // 1) Train the cheapest troop with the whole stock. A failure here must NOT stop the
            //    donation below.
            var storage = context.Storages.FirstOrDefault(x => x.VillageId == task.VillageId.Value);
            long[]? trainStock = storage is null ? null : new long[] { storage.Wood, storage.Clay, storage.Iron, storage.Crop };
            if (task.Pass >= 2)
            {
                // Later passes: the database stock is the one pass 1 left behind (about empty after the donation), but
                // shipments arrived since. The page we are on (Rally Point) shows the real stock.
                var liveHtml = await ReadResourceBarAsync(browser, token);
                var live = new long[] { StorageParser.GetWood(liveHtml), StorageParser.GetClay(liveHtml), StorageParser.GetIron(liveHtml), StorageParser.GetCrop(liveHtml) };
                if (live.All(x => x >= 0)) trainStock = live;
            }
            var trained = 0;
            if (trainStock is null)
            {
                logger.Warning("No known stock for {VillageId} yet, skipping the training step.", task.VillageId);
            }
            else
            {
                var trainResult = await trainCheapestTroopCommand.HandleAsync(
                    new(task.VillageId, trainStock[0], trainStock[1], trainStock[2], trainStock[3]), token);
                if (trainResult.IsFailed)
                {
                    if (token.IsCancellationRequested) return Abort(pauseToken, trainResult.Errors, logger);
                    logger.Warning("Training failed in {VillageId}, still donating what is there: {Errors}",
                        task.VillageId, string.Join(" | ", trainResult.Errors.Select(e => e.Message)));
                }
                else
                {
                    trained = trainResult.Value;
                }
            }

            // 2) Whatever is left, read live off the page we are on (the resource bar is on every
            //    in-game page) instead of tracking what training consumed.
            // 2026-10-23 live log: Wood came back as -1 on BOTH defends (clay/iron/crop were fine), so
            // ~3.8k wood stayed in the village and the log said "donated 11465 of 11464". The parser
            // returns -1 when it cannot read a value. An unreadable value is therefore asked for as
            // "all" (AskForAllAmount): the donation command caps every resource at the alliance page's own
            // maximum, which is the real stock, so nothing can be over-donated.
            var resourceHtml = await ReadResourceBarAsync(browser, token);
            var rawStock = new[]
            {
                StorageParser.GetWood(resourceHtml),
                StorageParser.GetClay(resourceHtml),
                StorageParser.GetIron(resourceHtml),
                StorageParser.GetCrop(resourceHtml),
            };
            var unreadable = rawStock.Count(x => x < 0);
            if (unreadable > 0)
            {
                // 2026-10-24: wood reads -1 on every defend (3 logs). Say what the node looked like, and
                // save the page once an hour so the real cause can be seen.
                var resourceIds = new[] { "l1", "l2", "l3", "l4" };
                var nodeInfo = string.Join("; ", Enumerable.Range(0, 4).Where(i => rawStock[i] < 0).Select(i =>
                {
                    var node = resourceHtml.GetElementbyId(resourceIds[i]);
                    return node is null
                        ? $"#{resourceIds[i]} missing"
                        : $"#{resourceIds[i]} text='{node.InnerText.Trim()}' class='{node.GetAttributeValue("class", "")}'";
                }));
                logger.Warning("Defend in {VillageId}: {Count} resource value(s) could not be read from the page ({Values}; {Nodes}), donating those as 'all' (capped by the alliance page).",
                    task.VillageId, unreadable, string.Join("/", rawStock), nodeInfo);
                if (DateTime.Now - _lastUnreadableDump > UnreadableDumpInterval)
                {
                    _lastUnreadableDump = DateTime.Now;
                    await PageDump.SaveAsync(browser, logger, $"resource-unreadable-{task.VillageId.Value}");
                }
            }
            var stock = new DefendResources(
                rawStock[0] < 0 ? AskForAllAmount : rawStock[0],
                rawStock[1] < 0 ? AskForAllAmount : rawStock[1],
                rawStock[2] < 0 ? AskForAllAmount : rawStock[2],
                rawStock[3] < 0 ? AskForAllAmount : rawStock[3]);
            if (stock.Total <= 0)
            {
                logger.Information("Nothing left to donate in {VillageId} (trained {Trained}).", task.VillageId, trained);
                return Result.Ok();
            }

            // 3) Donate all of it to the alliance's Recruitment bonus. The command caps each resource at
            //    the page's own maximum (= this village's stock) and at the daily limit; anything it
            //    cannot donate stays in the village.
            var donateResult = await donateAllianceBonusCommand.HandleAsync(
                new(task.VillageId, stock.Wood, stock.Clay, stock.Iron, stock.Crop, DonationTimeoutSeconds), token);
            if (donateResult.IsFailed) return Abort(pauseToken, donateResult.Errors, logger);

            logger.Information(
                "Defend done for {VillageId}: trained {Trained} troop(s), donated {Donated} resources to an alliance bonus (Recruitment, else the first open one){Note}.",
                task.VillageId, trained, donateResult.Value,
                unreadable > 0 || donateResult.Value >= stock.Total ? "" : " (the rest stays in the village)");

            return Result.Ok();
        }
    }
}
