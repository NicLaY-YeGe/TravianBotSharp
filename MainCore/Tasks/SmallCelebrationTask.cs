using MainCore.Commands.Features.Celebration;
using MainCore.Commands.Features.Scheduling;
using MainCore.Commands.UI.Misc;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    [Handler]
    public static partial class SmallCelebrationTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Small celebration";

            public override bool CanStart(AppDbContext context)
            {
                var enabled = context.BooleanByName(VillageId, VillageSettingEnums.SmallCelebrationEnable);
                if (!enabled) return false;

                var busyUntil = context.ByName(VillageId, VillageSettingEnums.SmallCelebrationBusyUntilUnixTime);
                if (busyUntil <= 0) return true;

                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                return now >= busyUntil;
            }
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            IChromeBrowser browser,
            ToTownHallPageCommand.Handler toTownHallPageCommand,
            HoldCelebrationCommand.Handler holdCelebrationCommand,
            SaveVillageSettingCommand.Handler saveVillageSettingCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var pageResult = await toTownHallPageCommand.HandleAsync(new(task.VillageId), cancellationToken);
            if (pageResult.IsFailed)
            {
                if (pageResult.HasError<MissingBuilding>())
                {
                    var settings = new Dictionary<VillageSettingEnums, int>() {
                        { VillageSettingEnums.SmallCelebrationEnable, 0 }
                    };
                    await saveVillageSettingCommand.HandleAsync(new(task.AccountId, task.VillageId, settings), cancellationToken);
                    logger.Warning("No town hall in this village, disabling small celebration.");
                    return Skip.Error.WithErrors(pageResult.Errors);
                }
                if (!SecondaryFailure.MustPassThrough(pageResult, cancellationToken))
                    await SetBusyUntil(task, saveVillageSettingCommand, Random.Shared.Next(10, 21) * 60, cancellationToken);
                return SecondaryFailure.Defer(pageResult, cancellationToken, logger, $"Small celebration in {task.VillageId}: could not open the Town Hall");
            }

            // If a celebration is already running, remember when it finishes so we don't
            // bother revisiting the Town Hall until then - instead of retrying every cycle.
            var secondsRemaining = TownHallParser.GetOngoingCelebrationSecondsRemaining(browser.Html);
            if (secondsRemaining is not null)
            {
                // 2026-10-25: exact end plus a 30-60 s buffer (QueueDeferRules).
                var waitSeconds = QueueDeferRules.BusySeconds(secondsRemaining, Random.Shared);
                await SetBusyUntil(task, saveVillageSettingCommand, waitSeconds, cancellationToken);
                logger.Information("Celebration already running in {VillageId}, {Seconds}s left - won't check again for {Wait}s (its end plus a small buffer).", task.VillageId, secondsRemaining.Value, waitSeconds);
                return Result.Ok();
            }

            var result = await holdCelebrationCommand.HandleAsync(new(task.VillageId, HoldCelebrationCommand.SmallCelebration), cancellationToken);
            if (result.IsFailed)
            {
                if (!SecondaryFailure.MustPassThrough(result, cancellationToken))
                    await SetBusyUntil(task, saveVillageSettingCommand, Random.Shared.Next(10, 21) * 60, cancellationToken);
                return SecondaryFailure.Defer(result, cancellationToken, logger, $"Small celebration in {task.VillageId}: could not hold the celebration");
            }

            // Never come back to this page before the game says something can have changed (repeatedly
            // hammering the same page looks bad even when each visit is harmless):
            //   - a celebration shows as running on the page we are on now: wait for its end + buffer;
            //   - otherwise (not available - resources short / level too low - or just started and the
            //     page we hold is not refreshed yet): 45-60 minutes, random. It used to be a fixed 20
            //     minutes (a visit every 20-22 minutes per village in the 2026-10-24 log). A celebration
            //     that was in fact just started is then found running at that visit and gets its exact
            //     end from the branch above.
            var runningAfter = TownHallParser.GetOngoingCelebrationSecondsRemaining(browser.Html);
            var nextWaitSeconds = QueueDeferRules.BusySeconds(runningAfter, Random.Shared);
            await SetBusyUntil(task, saveVillageSettingCommand, nextWaitSeconds, cancellationToken);

            if (runningAfter is null)
            {
                logger.Information(
                    "Town hall in {VillageId}: no celebration readable as running (queue table on the page: {HasTable}) - next visit in {Minutes} min.",
                    task.VillageId, TrainQueueParser.HasQueueTable(browser.Html), nextWaitSeconds / 60);
            }
            else
            {
                logger.Information("Celebration in {VillageId} ends in {Seconds}s - next visit in {Wait}s.", task.VillageId, runningAfter.Value, nextWaitSeconds);
            }

            return Result.Ok();
        }

        private static async System.Threading.Tasks.Task SetBusyUntil(Task task, SaveVillageSettingCommand.Handler saveVillageSettingCommand, int secondsFromNow, CancellationToken cancellationToken)
        {
            var busyUntil = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + secondsFromNow;
            var settings = new Dictionary<VillageSettingEnums, int>() {
                { VillageSettingEnums.SmallCelebrationBusyUntilUnixTime, (int)busyUntil }
            };
            await saveVillageSettingCommand.HandleAsync(new(task.AccountId, task.VillageId, settings), cancellationToken);
        }
    }
}
