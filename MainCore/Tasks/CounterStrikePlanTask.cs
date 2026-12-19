using MainCore.Commands.Features.CounterStrike;
using MainCore.Commands.Features.DodgeTroop;
using MainCore.Commands.Features.SyncAttack;
using MainCore.Parsers;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // 2026-12-18 (user request, "dönüşte gafil avlama"): queued next to Dodge when a village is under attack.
    // Reads the Rally Point's incoming attacks (origin coordinates + seconds to impact), and for each attacker
    // village works out when his slow army is home again (CounterStrikeRules) and schedules ONE
    // CounterStrikeSendTask whose click lands our troops there right after. Re-runs every ~5 minutes while
    // attacks are pending, so a later wave from the same village moves the plan to the last wave.
    //
    // Our own travel time P: remembered measurement > probe (open the send form of the fixed village, fill the
    // troops, read the confirmation screen, do NOT confirm) - the probe is skipped when the impact is less than
    // 6 minutes away, those minutes belong to Dodge/Defend (the same window AttackReservation protects) >
    // computed from the typed server speed. Server speed: typed (setting) or derived from P.
    // Conservative skips are logged, none pauses the bot.
    [Handler]
    public static partial class CounterStrikePlanTask
    {
        private const int NoProbeWithinSeconds = 360;
        private const int ReservationLeadSeconds = CounterStrikeSendTask.PrepLeadSeconds + 30;

        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Counter-strike plan";

            public override string Key => $"{AccountId}-{VillageId}-counterstrike-plan";

            public override bool CanStart(AppDbContext context)
            {
                if (!context.BooleanByName(AccountId, AccountSettingEnums.EnableCounterStrike)) return false;
                if (context.ByName(AccountId, AccountSettingEnums.CounterStrikeVillageId) <= 0) return false;

                var village = context.Villages.FirstOrDefault(x => x.Id == VillageId.Value);
                return village is not null && village.IsUnderAttack;
            }
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ToRallyPointOverviewCommand.Handler toOverviewCommand,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            ITaskManager taskManager,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var accountId = task.AccountId;
            if (!task.CanStart(context)) return Skip.Error;

            var senderId = new VillageId(context.ByName(accountId, AccountSettingEnums.CounterStrikeVillageId));
            var sender = context.Villages.FirstOrDefault(v => v.AccountId == accountId.Value && v.Id == senderId.Value);
            var attacked = context.Villages.FirstOrDefault(v => v.Id == task.VillageId.Value);
            if (sender is null || attacked is null)
            {
                logger.Warning("Counter-strike: the sending village {Id} (Account Setting) was not found - skipped.", senderId);
                return Skip.Error;
            }

            var tribe = (TribeEnums)context.ByName(accountId, AccountSettingEnums.Tribe);
            if (tribe == TribeEnums.Any)
            {
                logger.Warning("Counter-strike: tribe is not set in Account Setting - skipped.");
                return Skip.Error;
            }

            var slots = RallyPointTroopSlots.GetSlots(tribe);
            var configured = new Dictionary<int, long>();
            for (var slot = 1; slot <= Math.Min(10, slots.Count); slot++)
            {
                var setting = (AccountSettingEnums)((int)AccountSettingEnums.CounterStrikeTroop1 + slot - 1);
                var amount = context.ByName(accountId, setting);
                if (amount > 0) configured[slot] = amount;
            }
            if (configured.Count == 0)
            {
                logger.Warning("Counter-strike: no troop amounts are configured - skipped.");
                return Skip.Error;
            }

            var mySpeed = CounterStrikeRules.SlowestSpeed(configured.Keys.Select(s => slots[s - 1]));
            var typedServerSpeed = context.ByName(accountId, AccountSettingEnums.CounterStrikeServerSpeed);
            var enemySpeed = context.ByName(accountId, AccountSettingEnums.CounterStrikeEnemySpeed);
            if (enemySpeed <= 0) enemySpeed = (int)CounterStrikeRules.DefaultEnemySpeed;
            var maxLate = context.ByName(accountId, AccountSettingEnums.CounterStrikeMaxLateSeconds);
            if (maxLate <= 0) maxLate = CounterStrikeRules.DefaultMaxLateSeconds;
            maxLate = Math.Min(maxLate, 30);

            var overviewResult = await toOverviewCommand.HandleAsync(new(task.VillageId), cancellationToken);
            if (overviewResult.IsFailed)
            {
                if (overviewResult.HasError<MissingBuilding>()) return Skip.Error.WithErrors(overviewResult.Errors);
                return overviewResult;
            }

            var readAt = DateTime.Now;
            var targets = CounterStrikeRules.SelectTargets(RallyPointOverviewParser.GetIncomingMovements(browser.Html));
            if (targets.Count == 0)
            {
                logger.Information("Counter-strike: no incoming attack with a readable origin on {VillageId} - nothing to plan.", task.VillageId);
                return Skip.Error;
            }

            foreach (var target in targets)
            {
                var impactAt = readAt.AddSeconds(target.Seconds);
                if (CounterStrikeMemory.WasFired(accountId.Value, target.X, target.Y, impactAt)) continue;

                var radius = target.TileId is { } tile ? MapTiles.InferRadius(tile, target.X, target.Y) : null;
                var myDistance = CounterStrikeRules.Distance(sender.X, sender.Y, target.X, target.Y, radius);
                var enemyDistance = CounterStrikeRules.Distance(target.X, target.Y, attacked.X, attacked.Y, radius);

                // 1) own travel time P
                var travel = CounterStrikeMemory.GetTravel(accountId.Value, senderId.Value, target.X, target.Y);
                if (travel is null && target.Seconds > NoProbeWithinSeconds)
                {
                    double? measured = null;
                    var probeResult = await ProbeAsync(senderId, target, configured, toSendTroopsPageCommand, sendTroopsCommand, m => measured = m, cancellationToken);
                    if (probeResult.IsFailed)
                    {
                        if (cancellationToken.IsCancellationRequested) return Cancel.Error;
                        logger.Warning("Counter-strike: probing the way to ({X}|{Y}) failed: {Errors}", target.X, target.Y, string.Join(" | ", probeResult.Errors.Select(e => e.Message)));
                    }
                    else if (measured is > 0)
                    {
                        travel = measured;
                        CounterStrikeMemory.RememberTravel(accountId.Value, senderId.Value, target.X, target.Y, measured.Value);
                    }
                }
                if (travel is null && typedServerSpeed > 0 && mySpeed is not null)
                {
                    travel = Math.Round(CounterStrikeRules.TravelSeconds(myDistance, mySpeed.Value, typedServerSpeed));
                }
                if (travel is null)
                {
                    logger.Warning("Counter-strike: cannot work out our travel time to ({X}|{Y}) (no measurement and no typed server speed) - skipped.", target.X, target.Y);
                    continue;
                }

                // 2) server speed
                double? serverSpeed = typedServerSpeed > 0
                    ? typedServerSpeed
                    : (mySpeed is null ? null : CounterStrikeRules.DeriveServerSpeed(myDistance, mySpeed.Value, travel.Value));
                if (serverSpeed is null)
                {
                    logger.Warning("Counter-strike: server speed unknown (type it in Account Setting) - ({X}|{Y}) skipped.", target.X, target.Y);
                    continue;
                }

                // 3) plan
                var plan = CounterStrikeRules.Compute(impactAt, enemyDistance, enemySpeed, serverSpeed.Value, travel.Value, maxLate);
                logger.Information(
                    "Counter-strike plan for ({X}|{Y}): impact {Impact:HH:mm:ss}, his army home {Home:HH:mm:ss} (distance {Dist:0.0}, speed x{Speed}), our way {P:0} s, click at {Click:HH:mm:ss}.",
                    target.X, target.Y, plan.ImpactAt, plan.ReturnAt, enemyDistance, serverSpeed, travel, plan.ConfirmAt);

                if (!CounterStrikeRules.IsFeasible(plan, DateTime.Now, CounterStrikeSendTask.PrepLeadSeconds + 10))
                {
                    logger.Warning("Counter-strike on ({X}|{Y}): the click time {Click:HH:mm:ss} is too close or already past - not planned.", target.X, target.Y, plan.ConfirmAt);
                    continue;
                }

                var key = CounterStrikeSendTask.KeyFor(accountId, senderId, target.X, target.Y);
                var existing = taskManager.GetTaskList(accountId).ToArray().OfType<CounterStrikeSendTask.Task>().FirstOrDefault(t => t.Key == key);
                if (existing is not null)
                {
                    if (Math.Abs((existing.ConfirmAt - plan.ConfirmAt).TotalSeconds) < 1) continue;
                    if ((existing.ExecuteAt - DateTime.Now).TotalSeconds < 90) continue; // about to run: do not touch
                    taskManager.Remove(accountId, existing);
                }

                var sendTask = new CounterStrikeSendTask.Task(accountId, senderId, target.X, target.Y, plan.ConfirmAt, plan.ImpactAt, maxLate, travel.Value);
                AttackWakeWindow.Apply(context, taskManager, accountId, sendTask.ExecuteAt, plan.ArrivalAt, sendTask.SetWakeWindow, logger);
                taskManager.Add(sendTask);
                AttackReservationStore.RegisterFixed(accountId.Value, -senderId.Value, plan.ConfirmAt, ReservationLeadSeconds, DateTime.Now);
            }

            // Look again in ~5 minutes while attacks are still pending (later waves move the plan).
            task.ExecuteAt = DateTime.Now.AddSeconds(Random.Shared.Next(270, 331));
            return Result.Ok();
        }

        // Fill the form of the fixed village and read the confirmation screen - nothing is sent (Confirm: false).
        private static async Task<Result> ProbeAsync(
            VillageId senderId,
            CounterStrikeTarget target,
            Dictionary<int, long> configured,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            Action<double> onTravel,
            CancellationToken cancellationToken)
        {
            var toPage = await toSendTroopsPageCommand.HandleAsync(new(senderId), cancellationToken);
            if (toPage.IsFailed) return Result.Fail(toPage.Errors);

            var probe = await sendTroopsCommand.HandleAsync(
                new(senderId, target.X, target.Y, RallyPointEventTypeEnums.AttackNormal, configured, Confirm: false, OnTravelSeconds: onTravel),
                cancellationToken);
            return probe.IsFailed ? Result.Fail(probe.Errors) : Result.Ok();
        }
    }
}
