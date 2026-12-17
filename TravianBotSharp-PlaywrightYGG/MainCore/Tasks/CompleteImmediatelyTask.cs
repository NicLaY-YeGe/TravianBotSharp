using MainCore.Commands.Features.CompleteImmediately;
using MainCore.Commands.Features.UpgradeBuilding;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    [Handler]
    public static partial class CompleteImmediatelyTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Complete immediately";

            // 2026-12-17 (user decision): the first Main Building level (rebuild of a destroyed one) is finished with gold at once,
            // whatever the village setting says - without a Main Building its build time is very long. Set by CanStart.
            public bool ForcedMainBuilding { get; private set; }

            // Memory only: when the forced completion was last tried per village, so a failure (no gold, no button) is not retried
            // on every page visit that re-adds this task.
            private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> LastForcedAttempt = new();
            private static readonly TimeSpan ForcedRetryGap = TimeSpan.FromMinutes(10);

            internal static void MarkForcedAttempt(VillageId villageId) => LastForcedAttempt[villageId.Value] = DateTime.Now;

            private static List<BuildingEnums> UnskippableBuildings = new()
            {
                BuildingEnums.Residence,
                BuildingEnums.Palace,
                BuildingEnums.CommandCenter,
            };

            public override bool CanStart(AppDbContext context)
            {
                var queueBuildings = context.QueueBuildings
                    .Where(x => x.VillageId == VillageId.Value)
                    .ToList();

                // empty
                if (queueBuildings.Count == 0) return false;
                // contains unskippable building
                if (queueBuildings.Any(x => UnskippableBuildings.Contains(x.Type))) return false;

                ForcedMainBuilding = false;
                var forced = queueBuildings.Any(x => EssentialBuildingRules.IsMainBuildingFirstLevel(x.Type, x.Level)
                    && x.CompleteTime > DateTime.Now.AddMinutes(1));
                if (forced
                    && (!LastForcedAttempt.TryGetValue(VillageId.Value, out var last) || DateTime.Now - last > ForcedRetryGap))
                {
                    ForcedMainBuilding = true;
                    return true;
                }

                var settingEnable = context.BooleanByName(VillageId, VillageSettingEnums.CompleteImmediately);
                if (!settingEnable) return false;

                var completeImmediatelyMinimumTime = context.ByName(VillageId, VillageSettingEnums.CompleteImmediatelyTime);
                var requiredTime = DateTime.Now.AddMinutes(completeImmediatelyMinimumTime);

                var anyBuilding = queueBuildings
                    .Where(x => x.CompleteTime > requiredTime)
                    .Any();

                return anyBuilding;
            }
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            ToDorfCommand.Handler toDorfCommand,
            CompleteImmediatelyCommand.Handler completeImmediatelyCommand,
            ITaskManager taskManager,
            CancellationToken cancellationToken)
        {
            if (task.ForcedMainBuilding) Task.MarkForcedAttempt(task.VillageId);

            // A failed forced completion (no gold, button missing) only skips: it must never Retry/Stop the account.
            Result Failed(Result failed) => task.ForcedMainBuilding ? Skip.Error.WithErrors(failed.Errors) : failed;

            Result result;
            result = await toDorfCommand.HandleAsync(new(0), cancellationToken);
            if (result.IsFailed) return Failed(result);
            result = await completeImmediatelyCommand.HandleAsync(new(), cancellationToken);
            if (result.IsFailed) return Failed(result);

            taskManager.AddOrUpdate(new UpgradeBuildingTask.Task(task.AccountId, task.VillageId));

            return Result.Ok();
        }
    }
}