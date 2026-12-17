using MainCore.Commands.Features.Scheduling;
using MainCore.Commands.Features.UpgradeBuilding;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    [Handler]
    public static partial class UpgradeBuildingTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Upgrade building";
        }

        // 2026-11-07 (user decision): a building was just started - let the village's troop training look at what is left
        // 10-20 s from now instead of at its own (possibly hours away) time. Only moves the task earlier, never forces a
        // batch (intervals, busy queue, horizon and construction reserve still decide). See TrainKickRules.
        private static void KickTrainTroop(Task task, AppDbContext context, ITaskManager taskManager, ILogger logger)
        {
            try
            {
                if (!context.BooleanByName(task.VillageId, VillageSettingEnums.TrainTroopEnable)) return;
                // 2026-11-13: the share mode has no visit times to bring forward (it reacts to the stock itself).
                if (context.BooleanByName(task.VillageId, VillageSettingEnums.TrainShareEnable)) return;

                var current = taskManager.GetTaskList(task.AccountId)
                    .OfType<TrainTroopTask.Task>()
                    .FirstOrDefault(x => x.VillageId == task.VillageId);

                var kick = TrainKickRules.KickTime(DateTime.Now, current?.ExecuteAt, Random.Shared);
                if (kick is null) return;

                var kickTask = new TrainTroopTask.Task(task.AccountId, task.VillageId) { ExecuteAt = kick.Value };
                taskManager.AddOrUpdate<TrainTroopTask.Task>(kickTask);
                logger.Information("Upgrade building in {VillageId}: a building was started, troop training looks at the rest at {Time:HH:mm:ss}.", task.VillageId, kick.Value);
            }
            catch (Exception ex)
            {
                // A helper must never fail the build task.
                logger.Warning("Upgrade building in {VillageId}: could not bring the troop training forward ({Reason}).", task.VillageId, ex.Message);
            }
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            ILogger logger,
            IChromeBrowser browser,
            AppDbContext context,
            ITaskManager taskManager,
            GetBuildPlanCommand.Handler getBuildPlanCommand,
            FindAffordableBuildCommand.Handler findAffordableBuildCommand,
            ToBuildPageCommand.Handler toBuildPageCommand,
            ToDorfCommand.Handler toDorfCommand,
            HandleResourceCommand.Handler handleResourceCommand,
            ResolveMissingPrerequisiteCommand.Handler resolveMissingPrerequisiteCommand,
            AddCroplandCommand.Handler addCroplandCommand,
            HandleUpgradeCommand.Handler handleUpgradeCommand,
            UpdateBuildingCommand.Handler updateBuildingCommand,
            CancellationToken cancellationToken)
        {
            // 2026-12-13: per-village construction pause (Build tab). ExecuteAt stays unchanged, so the task is dropped (CLAUDE.md
            // rule 16); the resume button queues it again. The construction reserve is released so troops / shipments can use the stock.
            if (context.BooleanByName(task.VillageId, VillageSettingEnums.BuildingPaused))
            {
                ConstructionNeed.Clear(task.VillageId);
                ConstructionHold.Clear(task.VillageId);
                logger.Information("Upgrade building in {VillageId}: construction is paused for this village (Build tab) - nothing is built until it is resumed.", task.VillageId);
                return Result.Ok();
            }

            Result result;

            // Safety net: how many times this single run may auto-queue a Warehouse/Granary upgrade
            // (one for each side is the realistic worst case) before falling back to the old Stop.
            const int maxStorageResolutions = 2;
            var storageResolutions = 0;
            const int maxCropResolutions = 2;
            var cropResolutions = 0;

            // 2026-11-19 (flexible build order, see FlexibleBuildRules): a plan taken from BEHIND the first job of the list while that
            // job waits for resources. The first job keeps its place; when the out-of-order plan itself cannot be paid, the task
            // waits for the first job (leadNextAt), not for the candidate.
            NormalBuildPlan? bypassPlan = null;
            DateTime? leadNextAt = null;
            var bypassCount = 0;

            while (true)
            {
                if (cancellationToken.IsCancellationRequested) return Cancel.Error;

                NormalBuildPlan plan;
                var isBypass = bypassPlan is not null;
                if (isBypass)
                {
                    plan = bypassPlan!;
                    bypassPlan = null;
                }
                else
                {
                    var (_, isFailed, builtPlan, errors) = await getBuildPlanCommand.HandleAsync(new(task.AccountId, task.VillageId), cancellationToken);
                    if (isFailed)
                    {
                        var nextExecuteErrors = errors.OfType<NextExecuteError>().OrderBy(x => x.NextExecute).ToList();
                        if (nextExecuteErrors.Count > 0)
                        {
                            task.ExecuteAt = nextExecuteErrors.Select(x => x.NextExecute).Min();
                        }

                        // 2026-11-07 (construction reserve): a full build queue keeps the plan's cost known and notes
                        // when the slot frees; any other reason (no jobs, ...) means nothing is waiting for resources.
                        var queueFull = nextExecuteErrors.Where(x => x.PrerequisiteLevel == 0).ToList();
                        if (queueFull.Count > 0)
                        {
                            ConstructionNeed.SetSlotBusyUntil(task.VillageId, queueFull.Min(x => x.NextExecute));
                        }
                        else
                        {
                            ConstructionNeed.Clear(task.VillageId);
                        }

                        // Nothing (buildable) is waiting for resources: troops may use them again.
                        ConstructionHold.Clear(task.VillageId);
                        return Skip.Error.WithErrors(errors);
                    }

                    plan = builtPlan;
                }

                logger.Information("Build {Type} to level {Level} at location {Location}", plan.Type, plan.Level, plan.Location);
                ConstructionNeed.ClearSlotBusy(task.VillageId);
                if (!isBypass) ConstructionNeed.ClearWaiting(task.VillageId);

                // 2026-11-21: a plan taken from behind the first job did not pass GetBuildPlanCommand, which is what brings the browser to
                // the village page. The browser still stood on the first job's build page, ToBuildingByLocation found no link for the
                // candidate's slot and timed out after 180 s (live log 2026-11-20 18:05). Go to the right village page first.
                if (isBypass)
                {
                    result = await toDorfCommand.HandleAsync(new(plan.Location <= 18 ? 1 : 2), cancellationToken);
                    if (result.IsFailed) return result;
                }

                result = await toBuildPageCommand.HandleAsync(new(task.VillageId, plan), cancellationToken);
                if (result.IsFailed) return result;

                result = await handleResourceCommand.HandleAsync(new(task.AccountId, task.VillageId, plan), cancellationToken);
                if (result.IsFailed)
                {
                    if (result.HasError<LackOfFreeCrop>())
                    {
                        if (!await addCroplandCommand.HandleAsync(new(task.VillageId), cancellationToken))
                        {
                            task.ExecuteAt = DateTime.Now.AddHours(UpgradeWaitRules.NoCroplandSuspendHours);
                            logger.Warning("Upgrade building in {VillageId}: not enough free crop and no cropland left to upgrade - building tasks suspended until {Time:HH:mm}.", task.VillageId, task.ExecuteAt);
                            return Skip.Error.WithErrors(result.Errors);
                        }
                        continue;
                    }

                    if (result.HasError<StorageLimit>())
                    {
                        // The building costs more of a resource than the warehouse/granary can ever hold,
                        // so waiting never helps. Instead of pausing the whole account, put the missing
                        // storage upgrade at the top of the build queue (same mechanism as missing
                        // prerequisites) and loop - GetBuildPlanCommand will pick it up next.
                        var storageError = result.Errors.OfType<StorageLimit>().First();
                        if (storageResolutions < maxStorageResolutions)
                        {
                            storageResolutions++;
                            var queued = await resolveMissingPrerequisiteCommand.HandleAsync(new(task.VillageId, storageError.Building, 0), cancellationToken);
                            if (queued)
                            {
                                logger.Information("{Building} is too small for {Type} level {Level}, queued a {Building} upgrade first.", storageError.Building, plan.Type, plan.Level, storageError.Building);
                                continue;
                            }
                        }

                        // 2026-12-08 (rule 4): never pause the account for this. Look again later; the plan stays first in the list.
                        task.ExecuteAt = DateTime.Now.AddMinutes(Random.Shared.Next(30, 46));
                        logger.Warning("Upgrade building in {VillageId}: {Plan} costs more than the storage can hold and no storage upgrade could be queued - looking again at {Time:HH:mm}.", task.VillageId, plan.Type, task.ExecuteAt);
                        return Skip.Error.WithErrors(result.Errors);
                    }
                    if (result.HasError<MissingResource>())
                    {
                        var time = UpgradeParser.GetTimeWhenEnoughResource(browser.Html, plan.Type);
                        var blockedMessage = UpgradeParser.GetBlockedMessage(browser.Html, plan.Type);
                        var cropBlocked = UpgradeWaitRules.IsCropProductionBlocked(blockedMessage);
                        // 2026-10-27: crop production is negative - queue a cropland upgrade as the FIRST job
                        // (any other plan, e.g. Grain Mill, can never be built before crop production rises).
                        if (cropBlocked && plan.Type != BuildingEnums.Cropland)
                        {
                            if (cropResolutions < maxCropResolutions)
                            {
                                cropResolutions++;
                                if (await addCroplandCommand.HandleAsync(new(task.VillageId), cancellationToken))
                                {
                                    logger.Information("Crop production is too low for {Type} level {Level}: queued a cropland upgrade as the first job.", plan.Type, plan.Level);
                                    continue;
                                }
                            }

                            // No cropland left to upgrade: suspend this village's building tasks for a while.
                            task.ExecuteAt = DateTime.Now.AddHours(UpgradeWaitRules.NoCroplandSuspendHours);
                            logger.Warning("Upgrade building in {VillageId}: crop production is too low for {Type} level {Level} and there is no cropland left to upgrade - building tasks suspended until {Time:HH:mm}.", task.VillageId, plan.Type, plan.Level, task.ExecuteAt);
                            return Skip.Error.WithErrors(result.Errors);
                        }

                        // 2026-10-26: the page shows no countdown when crop production is too low; the old code then
                        // read 0 s and retried every ~16 s (678 runs in 3 h). See UpgradeWaitRules.
                        var nextWait = DateTime.Now.Add(UpgradeWaitRules.NextWait(time, cropBlocked, Random.Shared));

                        // 2026-11-19 (flexible build order): the FIRST job waits longer than the village setting allows - build the
                        // first job behind it that can be paid for right now instead of leaving the build slot idle. The first job
                        // keeps its place; it is looked at again after the out-of-order build.
                        // 2026-12-17 (user decision): a first job that is Main Building / Granary / Warehouse / Rally Point (up to level 3,
                        // i.e. the rebuild of a destroyed one) keeps its order - nothing is built in front of it.
                        if (!isBypass
                            && !cropBlocked
                            && !EssentialBuildingRules.IsEssential(plan.Type, plan.Level)
                            && bypassCount < FlexibleBuildRules.MaxBypassPerRun
                            && FlexibleBuildRules.ShouldLookBehind(
                                context.BooleanByName(task.VillageId, VillageSettingEnums.FlexibleBuildOrderEnable),
                                context.BooleanByName(task.VillageId, VillageSettingEnums.ApplyRomanQueueLogicWhenBuilding),
                                time,
                                context.ByName(task.VillageId, VillageSettingEnums.FlexibleBuildOrderWaitMinutes)))
                        {
                            var (_, noCandidate, candidate, _) = await findAffordableBuildCommand.HandleAsync(new(task.AccountId, task.VillageId), cancellationToken);
                            if (!noCandidate)
                            {
                                bypassCount++;
                                bypassPlan = candidate;
                                leadNextAt = nextWait;
                                logger.Information(
                                    "Upgrade building in {VillageId}: {Plan} has to wait {Wait} for resources (more than the {Limit} min allowed) - building {Candidate} instead, the first job keeps its place.",
                                    task.VillageId, plan, time, context.ByName(task.VillageId, VillageSettingEnums.FlexibleBuildOrderWaitMinutes), candidate);
                                continue;
                            }
                        }

                        // An out-of-order plan that could not be paid after all (the cost was an estimate): wait for the first job.
                        task.ExecuteAt = isBypass && leadNextAt is not null ? leadNextAt.Value : nextWait;
                        if (time <= TimeSpan.Zero)
                        {
                            logger.Warning(
                                cropBlocked
                                    ? "Upgrade building in {VillageId}: {Type} level {Level} is blocked by the game (\"{Message}\") - crop production is too low, nothing can be built here until it rises. Looking again at {Time:HH:mm}."
                                    : "Upgrade building in {VillageId}: could not read the time until enough resources (page says \"{Message}\"). Looking again at {Time:HH:mm}.",
                                task.VillageId, plan.Type, plan.Level, blockedMessage, task.ExecuteAt);
                        }

                        // "Construction first" village setting: troops of this village wait until then - not for a
                        // crop-blocked plan, which resources cannot unblock.
                        if (!cropBlocked) ConstructionHold.Set(task.VillageId, task.ExecuteAt);

                        // 2026-11-25: remember what the FIRST job is waiting for, so Overflow to hammer / Balance do not ship it away
                        // (live log 2026-11-25: village 33411 exported 44k wood while its job waited 5 h for 16870 wood). Not for an
                        // out-of-order candidate (its cost is not the waiting job's), not for a crop-blocked plan.
                        if (!cropBlocked && !isBypass)
                        {
                            var waitingCost = ConstructionNeed.GetCost(task.VillageId);
                            if (waitingCost is not null) ConstructionNeed.SetWaiting(task.VillageId, waitingCost, task.ExecuteAt);
                        }

                        // 2026-11-22: a known shortage with a set next look is a planned wait (TimerManager logs it as Information
                        // "Task X waits: ..."). A crop-blocked plan keeps the Warning path above.
                        if (cropBlocked) return Skip.Error.WithErrors(result.Errors);
                        var shortage = string.Join("; ", result.Errors.OfType<MissingResource>().Select(e => e.Message));
                        return Skip.Error.WithError(NextExecuteError.ResourcesMissing(task.ExecuteAt, $"{shortage} - looking again at {task.ExecuteAt:HH:mm}"));
                    }

                    return result;
                }

                result = await handleUpgradeCommand.HandleAsync(new(task.VillageId, plan), cancellationToken);
                if (result.IsFailed)
                {
                    // 2026-11-17: no button on the page - look again later, longer with every miss in a row (rule 16: a
                    // Skip with ExecuteAt unchanged would drop the task from the queue).
                    if (result.Errors.OfType<UpgradeBuildingError>().Any(x => x.IsButtonMissing))
                    {
                        var misses = UpgradeButtonMissingMemory.Add(task.VillageId);
                        task.ExecuteAt = DateTime.Now.Add(UpgradeWaitRules.ButtonMissingWait(misses, Random.Shared));
                        logger.Information("Upgrade building in {VillageId}: no upgrade button for {Type} at location {Location} ({Misses} time(s) in a row), looking again at {Time:HH:mm:ss}.", task.VillageId, plan.Type, plan.Location, misses, task.ExecuteAt);
                    }

                    // 2026-12-12: the page offered only the master-builder button = construction queue full (HandleUpgradeCommand gave
                    // the time). A planned wait: TimerManager logs it as Information, the task comes back when the queue frees.
                    var queueFull = result.Errors.OfType<NextExecuteError>().FirstOrDefault();
                    if (queueFull is not null && queueFull.NextExecute > DateTime.Now) task.ExecuteAt = queueFull.NextExecute;
                    return result;
                }

                UpgradeButtonMissingMemory.Reset(task.VillageId);
                logger.Information("Upgrade for {Type} at location {Location} completed successfully.", plan.Type, plan.Location);
                ConstructionHold.Clear(task.VillageId);
                KickTrainTroop(task, context, taskManager, logger);

                // The cost of the plan just built stays as the best estimate for the next one (the build queue is busy
                // now); HandleResourceCommand replaces it as soon as the next plan is read, the no-jobs path clears it.

                result = await updateBuildingCommand.HandleAsync(new(task.VillageId), cancellationToken);
                if (result.IsFailed) return result;
            }
        }
    }
}