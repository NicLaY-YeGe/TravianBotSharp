using MainCore.Tasks.Base;
using Microsoft.Extensions.DependencyInjection;

namespace MainCore.Services
{
    [RegisterSingleton<ICustomServiceScopeFactory, CustomServiceScopeFactory>]
    public class CustomServiceScopeFactory : ICustomServiceScopeFactory
    {
        private readonly IServiceScopeFactory _serviceScopeFactory;

        public CustomServiceScopeFactory(IServiceScopeFactory serviceScopeFactory)
        {
            _serviceScopeFactory = serviceScopeFactory;
        }

        public IServiceScope CreateScope()
        {
            return _serviceScopeFactory.CreateScope();
        }

        public IServiceScope CreateScope(AccountId accountId)
        {
            var scope = _serviceScopeFactory.CreateScope();
            var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();

            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var account = context.Accounts
               .Where(x => x.Id == accountId.Value)
               .Select(x => new
               {
                   x.Username,
                   x.Server,
               })
               .FirstOrDefault();

            if (account is null)
            {
                throw new InvalidOperationException($"Account with ID {accountId.Value} not found.");
            }

            var uri = new Uri(account.Server);

            dataService.AccountId = accountId;
            dataService.AccountData = $"{account.Username}_{uri.Host}";
            return scope;
        }
    }

    public static class CustomServiceScopeExtension
    {
        private static IHandler<T, Result> GetHandler<T>(this IServiceScope scope)
        {
            return scope.ServiceProvider.GetRequiredService<IHandler<T, Result>>();
        }

        public static async Task<Result> Execute(this IServiceScope scope, BaseTask task, CancellationToken cancellationToken)
        {
            switch (task)
            {
                case ClaimQuestTask.Task claimQuestTask:
                    var claimQuestTaskHandler = scope.GetHandler<ClaimQuestTask.Task>();
                    return await claimQuestTaskHandler.HandleAsync(claimQuestTask, cancellationToken);

                case CompleteImmediatelyTask.Task completeImmediatelyTask:
                    var completeImmediatelyTaskHandler = scope.GetHandler<CompleteImmediatelyTask.Task>();
                    return await completeImmediatelyTaskHandler.HandleAsync(completeImmediatelyTask, cancellationToken);

                case CropOasisScanTask.Task cropOasisScanTask:
                    var cropOasisScanTaskHandler = scope.GetHandler<CropOasisScanTask.Task>();
                    return await cropOasisScanTaskHandler.HandleAsync(cropOasisScanTask, cancellationToken);

                case LoginTask.Task loginTask:
                    var loginTaskHandler = scope.GetHandler<LoginTask.Task>();
                    return await loginTaskHandler.HandleAsync(loginTask, cancellationToken);

                case NpcTask.Task npcTask:
                    var npcTaskHandler = scope.GetHandler<NpcTask.Task>();
                    return await npcTaskHandler.HandleAsync(npcTask, cancellationToken);

                case RefreshVillageOverviewTask.Task refreshVillageOverviewTask:
                    var refreshVillageOverviewTaskHandler = scope.GetHandler<RefreshVillageOverviewTask.Task>();
                    return await refreshVillageOverviewTaskHandler.HandleAsync(refreshVillageOverviewTask, cancellationToken);

                case ReadVillagePopulationTask.Task readVillagePopulationTask:
                    var readVillagePopulationTaskHandler = scope.GetHandler<ReadVillagePopulationTask.Task>();
                    return await readVillagePopulationTaskHandler.HandleAsync(readVillagePopulationTask, cancellationToken);

                case BuyCropTask.Task buyCropTask:
                    var buyCropTaskHandler = scope.GetHandler<BuyCropTask.Task>();
                    return await buyCropTaskHandler.HandleAsync(buyCropTask, cancellationToken);

                case ShareTrainTask.Task shareTrainTask:
                    var shareTrainTaskHandler = scope.GetHandler<ShareTrainTask.Task>();
                    return await shareTrainTaskHandler.HandleAsync(shareTrainTask, cancellationToken);

                case SendCropTask.Task sendCropTask:
                    var sendCropTaskHandler = scope.GetHandler<SendCropTask.Task>();
                    return await sendCropTaskHandler.HandleAsync(sendCropTask, cancellationToken);

                case BalanceResourceTask.Task balanceResourceTask:
                    var balanceResourceTaskHandler = scope.GetHandler<BalanceResourceTask.Task>();
                    return await balanceResourceTaskHandler.HandleAsync(balanceResourceTask, cancellationToken);

                case SmithyUpgradeTask.Task smithyUpgradeTask:
                    var smithyUpgradeTaskHandler = scope.GetHandler<SmithyUpgradeTask.Task>();
                    return await smithyUpgradeTaskHandler.HandleAsync(smithyUpgradeTask, cancellationToken);

                case DemolishTask.Task demolishTask:
                    var demolishTaskHandler = scope.GetHandler<DemolishTask.Task>();
                    return await demolishTaskHandler.HandleAsync(demolishTask, cancellationToken);

                case SupplyFromHammerTask.Task supplyFromHammerTask:
                    var supplyFromHammerTaskHandler = scope.GetHandler<SupplyFromHammerTask.Task>();
                    return await supplyFromHammerTaskHandler.HandleAsync(supplyFromHammerTask, cancellationToken);

                case SmallCelebrationTask.Task smallCelebrationTask:
                    var smallCelebrationTaskHandler = scope.GetHandler<SmallCelebrationTask.Task>();
                    return await smallCelebrationTaskHandler.HandleAsync(smallCelebrationTask, cancellationToken);

                case OverflowToHammerTask.Task overflowToHammerTask:
                    var overflowToHammerTaskHandler = scope.GetHandler<OverflowToHammerTask.Task>();
                    return await overflowToHammerTaskHandler.HandleAsync(overflowToHammerTask, cancellationToken);

                case ParkTroopsTask.Task parkTroopsTask:
                    var parkTroopsTaskHandler = scope.GetHandler<ParkTroopsTask.Task>();
                    return await parkTroopsTaskHandler.HandleAsync(parkTroopsTask, cancellationToken);

                case DodgeTroopTask.Task dodgeTroopTask:
                    var dodgeTroopTaskHandler = scope.GetHandler<DodgeTroopTask.Task>();
                    return await dodgeTroopTaskHandler.HandleAsync(dodgeTroopTask, cancellationToken);

                case CounterStrikePlanTask.Task counterStrikePlanTask:
                    var counterStrikePlanTaskHandler = scope.GetHandler<CounterStrikePlanTask.Task>();
                    return await counterStrikePlanTaskHandler.HandleAsync(counterStrikePlanTask, cancellationToken);

                case CounterStrikeSendTask.Task counterStrikeSendTask:
                    var counterStrikeSendTaskHandler = scope.GetHandler<CounterStrikeSendTask.Task>();
                    return await counterStrikeSendTaskHandler.HandleAsync(counterStrikeSendTask, cancellationToken);

                case DefendDonateTask.Task defendDonateTask:
                    var defendDonateTaskHandler = scope.GetHandler<DefendDonateTask.Task>();
                    return await defendDonateTaskHandler.HandleAsync(defendDonateTask, cancellationToken);

                case RecallTroopTask.Task recallTroopTask:
                    var recallTroopTaskHandler = scope.GetHandler<RecallTroopTask.Task>();
                    return await recallTroopTaskHandler.HandleAsync(recallTroopTask, cancellationToken);

                case AutoSettleTask.Task autoSettleTask:
                    var autoSettleTaskHandler = scope.GetHandler<AutoSettleTask.Task>();
                    return await autoSettleTaskHandler.HandleAsync(autoSettleTask, cancellationToken);

                case SupplyForSettleTask.Task supplyForSettleTask:
                    var supplyForSettleTaskHandler = scope.GetHandler<SupplyForSettleTask.Task>();
                    return await supplyForSettleTaskHandler.HandleAsync(supplyForSettleTask, cancellationToken);

                case SleepTask.Task sleepTask:
                    var sleepTaskHandler = scope.GetHandler<SleepTask.Task>();
                    return await sleepTaskHandler.HandleAsync(sleepTask, cancellationToken);

                case StartAdventureTask.Task startAdventureTask:
                    var startAdventureTaskHandler = scope.GetHandler<StartAdventureTask.Task>();
                    return await startAdventureTaskHandler.HandleAsync(startAdventureTask, cancellationToken);

                case StartFarmListTask.Task startFarmListTask:
                    var startFarmListTaskHandler = scope.GetHandler<StartFarmListTask.Task>();
                    return await startFarmListTaskHandler.HandleAsync(startFarmListTask, cancellationToken);

                case TrainTroopTask.Task trainTroopTask:
                    var trainTroopTaskHandler = scope.GetHandler<TrainTroopTask.Task>();
                    return await trainTroopTaskHandler.HandleAsync(trainTroopTask, cancellationToken);

                case TrapTask.Task trapTask:
                    var trapTaskHandler = scope.GetHandler<TrapTask.Task>();
                    return await trapTaskHandler.HandleAsync(trapTask, cancellationToken);

                case UpdateBuildingTask.Task updateBuildingTask:
                    var updateBuildingTaskHandler = scope.GetHandler<UpdateBuildingTask.Task>();
                    return await updateBuildingTaskHandler.HandleAsync(updateBuildingTask, cancellationToken);

                case UpdateFarmListTask.Task updateFarmListTask:
                    var updateFarmListTaskHandler = scope.GetHandler<UpdateFarmListTask.Task>();
                    return await updateFarmListTaskHandler.HandleAsync(updateFarmListTask, cancellationToken);

                case UpdateVillageTask.Task updateVillageTask:
                    var updateVillageTaskHandler = scope.GetHandler<UpdateVillageTask.Task>();
                    return await updateVillageTaskHandler.HandleAsync(updateVillageTask, cancellationToken);

                case UpgradeBuildingTask.Task upgradeBuildingTask:
                    var upgradeBuildingTaskHandler = scope.GetHandler<UpgradeBuildingTask.Task>();
                    return await upgradeBuildingTaskHandler.HandleAsync(upgradeBuildingTask, cancellationToken);

                case SyncAttackPlanTask.Task syncAttackPlanTask:
                    var syncAttackPlanTaskHandler = scope.GetHandler<SyncAttackPlanTask.Task>();
                    return await syncAttackPlanTaskHandler.HandleAsync(syncAttackPlanTask, cancellationToken);

                case SendTroopsAtTimeTask.Task sendTroopsAtTimeTask:
                    var sendTroopsAtTimeTaskHandler = scope.GetHandler<SendTroopsAtTimeTask.Task>();
                    return await sendTroopsAtTimeTaskHandler.HandleAsync(sendTroopsAtTimeTask, cancellationToken);

                // 2026-10-03: WakeUpTask (wake window for timed sends). Every new Task type needs
                // its case here - see CLAUDE.md 2k.
                case WakeUpTask.Task wakeUpTask:
                    var wakeUpTaskHandler = scope.GetHandler<WakeUpTask.Task>();
                    return await wakeUpTaskHandler.HandleAsync(wakeUpTask, cancellationToken);

                case WaveAttackPlanTask.Task waveAttackPlanTask:
                    var waveAttackPlanTaskHandler = scope.GetHandler<WaveAttackPlanTask.Task>();
                    return await waveAttackPlanTaskHandler.HandleAsync(waveAttackPlanTask, cancellationToken);

                case ApplyBuildTemplateTask.Task applyBuildTemplateTask:
                    var applyBuildTemplateTaskHandler = scope.GetHandler<ApplyBuildTemplateTask.Task>();
                    return await applyBuildTemplateTaskHandler.HandleAsync(applyBuildTemplateTask, cancellationToken);

                case TradeRouteTask.Task tradeRouteTask:
                    var tradeRouteTaskHandler = scope.GetHandler<TradeRouteTask.Task>();
                    return await tradeRouteTaskHandler.HandleAsync(tradeRouteTask, cancellationToken);

                case RaidListTask.Task raidListTask:
                    var raidListTaskHandler = scope.GetHandler<RaidListTask.Task>();
                    return await raidListTaskHandler.HandleAsync(raidListTask, cancellationToken);

                // 2026-09-17, live bug: hero-revive-2026-09-12.zip ve oasis-scout-2026-09-15.zip
                // patch'leri kendi Task tiplerini (HeroReviveTask, SupplyForReviveTask,
                // OasisScoutTask) eklerken bu switch'e hiç dokunmamıştı - RaidListTask'ın
                // 2026-08-20'de yaşadığı AYNI hatanın tekrarı: "NotImplementedException: Task
                // Task is not implemented", HeroReviveTask her tetiklendiğinde (retry log'unda
                // "Revive hero will retry..." görülüyor) botu durduruyordu. Üç case de eksikti,
                // üçü de eklendi.
                case HeroReviveTask.Task heroReviveTask:
                    var heroReviveTaskHandler = scope.GetHandler<HeroReviveTask.Task>();
                    return await heroReviveTaskHandler.HandleAsync(heroReviveTask, cancellationToken);

                case SupplyForReviveTask.Task supplyForReviveTask:
                    var supplyForReviveTaskHandler = scope.GetHandler<SupplyForReviveTask.Task>();
                    return await supplyForReviveTaskHandler.HandleAsync(supplyForReviveTask, cancellationToken);

                case OasisScoutTask.Task oasisScoutTask:
                    var oasisScoutTaskHandler = scope.GetHandler<OasisScoutTask.Task>();
                    return await oasisScoutTaskHandler.HandleAsync(oasisScoutTask, cancellationToken);

                // 2026-09-19: RaidReportTask ("Yagma organize" scope A). Every new Task type
                // NEEDS a case here or it dies with the NotImplementedException below the first
                // time it runs - the mistake RaidListTask (2026-08-20) and the 2026-09-17 trio
                // already made once each.
                case RaidReportTask.Task raidReportTask:
                    var raidReportTaskHandler = scope.GetHandler<RaidReportTask.Task>();
                    return await raidReportTaskHandler.HandleAsync(raidReportTask, cancellationToken);

                // 2026-10-06: ClaimDailyQuestRewardTask.
                case ClaimDailyQuestRewardTask.Task claimDailyQuestRewardTask:
                    var claimDailyQuestRewardTaskHandler = scope.GetHandler<ClaimDailyQuestRewardTask.Task>();
                    return await claimDailyQuestRewardTaskHandler.HandleAsync(claimDailyQuestRewardTask, cancellationToken);

                // 2026-10-05: ScoutAutoAttackTask (auto attack after a scouting report).
                case ScoutAutoAttackTask.Task scoutAutoAttackTask:
                    var scoutAutoAttackTaskHandler = scope.GetHandler<ScoutAutoAttackTask.Task>();
                    return await scoutAutoAttackTaskHandler.HandleAsync(scoutAutoAttackTask, cancellationToken);

                // 2026-10-25: AttackCheckTask (periodic village-list look that starts Dodge/Defend).
                // Bootstrapped in RxQueue.AccountInitHandler too - both places, see CLAUDE.md rule 1.
                case AttackCheckTask.Task attackCheckTask:
                    var attackCheckTaskHandler = scope.GetHandler<AttackCheckTask.Task>();
                    return await attackCheckTaskHandler.HandleAsync(attackCheckTask, cancellationToken);

                default:
                    throw new NotImplementedException($"Task {task.GetType().Name} is not implemented");
            }
        }
    }
}