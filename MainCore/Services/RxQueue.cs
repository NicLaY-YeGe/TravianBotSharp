using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Concurrency;
using System.Reactive.Subjects;

namespace MainCore.Services
{
    [RegisterSingleton<IRxQueue, RxQueue>]
    public class RxQueue : IRxQueue
    {
        private readonly Subject<INotification> _notifications = new Subject<INotification>();
        private readonly IConnectableObservable<INotification> _connectableObservable;

        private readonly ICustomServiceScopeFactory _serviceScopeFactory;

        public RxQueue(ICustomServiceScopeFactory serviceScopeFactory)
        {
            _serviceScopeFactory = serviceScopeFactory;
            _connectableObservable = _notifications.ObserveOn(Scheduler.Default).Publish();
            _connectableObservable.Connect();
        }

        public void Enqueue(INotification notification)
        {
            _notifications.OnNext(notification);
        }

        public void Setup()
        {
            RegisterHandler<AccountInit>(AccountInitHandler);
            RegisterHandler<VillageTaskAdded>(VillageTaskAddedHandler);
        }

        private void AccountInitHandler(AccountInit notification)
        {
            var accountId = notification.AccountId;
            using var scope = _serviceScopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var taskManager = scope.ServiceProvider.GetRequiredService<ITaskManager>();

            taskManager.Add(new LoginTask.Task(accountId), first: true);

            var workTime = context.ByName(accountId, AccountSettingEnums.WorkTimeMin, AccountSettingEnums.WorkTimeMax);
            var sleepTask = new SleepTask.Task(accountId);
            sleepTask.ExecuteAt = DateTime.Now.AddMinutes(workTime);
            taskManager.AddOrUpdate<SleepTask.Task>(sleepTask);

            var startAdventureTask = new StartAdventureTask.Task(accountId);
            if (startAdventureTask.CanStart(context) && !taskManager.IsExist<StartAdventureTask.Task>(accountId))
            {
                taskManager.Add(startAdventureTask);
            }

            // 2026-09-12: hero revival's 3-tier fallback (see HeroReviveTask) - opt-in
            // (EnableAutoHeroRevive, default off), same conditional-add pattern as
            // StartAdventureTask right above.
            var heroReviveTask = new HeroReviveTask.Task(accountId);
            if (heroReviveTask.CanStart(context) && !taskManager.IsExist<HeroReviveTask.Task>(accountId))
            {
                taskManager.Add(heroReviveTask);
            }

            // 2026-09-19: reads the raid reports and pauses Raid List rows that keep losing
            // troops (see RaidReportTask) - same conditional-add pattern as the tasks above. With
            // no active Raid List row it re-arms itself without opening any page.
            var raidReportTask = new RaidReportTask.Task(accountId);
            if (raidReportTask.CanStart(context) && !taskManager.IsExist<RaidReportTask.Task>(accountId))
            {
                taskManager.Add(raidReportTask);
            }

            // 2026-10-06: collects the Daily Quests rewards (see ClaimDailyQuestRewardTask).
            var claimDailyQuestRewardTask = new ClaimDailyQuestRewardTask.Task(accountId);
            if (claimDailyQuestRewardTask.CanStart(context) && !taskManager.IsExist<ClaimDailyQuestRewardTask.Task>(accountId))
            {
                taskManager.Add(claimDailyQuestRewardTask);
            }

            // 2026-10-25: periodic attack look-out (see AttackCheckTask) - re-armed here after every
            // login / Restart, since TaskManager.Clear() wipes it like every other task.
            var attackCheckTask = new AttackCheckTask.Task(accountId);
            if (attackCheckTask.CanStart(context) && !taskManager.IsExist<AttackCheckTask.Task>(accountId))
            {
                taskManager.Add(attackCheckTask);
            }

            var villagesSpec = new VillagesSpec(accountId);
            var villages = context.Villages
                .WithSpecification(villagesSpec)
                .ToList();
            foreach (var village in villages)
            {
                var updateVillageTask = new UpdateVillageTask.Task(accountId, village);
                if (updateVillageTask.CanStart(context) && !taskManager.IsExist<UpdateVillageTask.Task>(accountId, village))
                {
                    taskManager.Add(updateVillageTask);
                }
                var trainTroopTask = new TrainTroopTask.Task(accountId, village);
                if (trainTroopTask.CanStart(context) && !taskManager.IsExist<TrainTroopTask.Task>(accountId, village))
                {
                    taskManager.Add(trainTroopTask);
                }

                // 2026-09-22, user request: auto-build traps at the Trapper (see TrapTask) -
                // same conditional-add pattern as trainTroopTask right above.
                var trapTask = new TrapTask.Task(accountId, village);
                if (trapTask.CanStart(context) && !taskManager.IsExist<TrapTask.Task>(accountId, village))
                {
                    taskManager.Add(trapTask);
                }

                // 2026-09-15, user request: Oasis Scout (see OasisScoutTask) - same
                // conditional-add pattern as updateVillageTask/trainTroopTask right above.
                var oasisScoutTask = new OasisScoutTask.Task(accountId, village);
                if (oasisScoutTask.CanStart(context) && !taskManager.IsExist<OasisScoutTask.Task>(accountId, village))
                {
                    taskManager.Add(oasisScoutTask);
                }

                // 2026-09-25, live bugfix: was deliberately left OUT of this bootstrap so a
                // normal login wouldn't silently re-arm a scan the user hadn't re-requested -
                // but MainLayoutViewModel.Restart() calls TaskManager.Clear() (wiping every
                // in-flight task, this one included) and THEN raises this same AccountInit
                // event, with no other path back in. Net effect confirmed live: a Restart
                // during a scan checked exactly 1 of 28 queued tiles, then the task vanished
                // for good even though CropScanEnable stayed 1 in the DB (that flag only
                // flips back to 0 on the queue-empty/finished path, which never ran). Adding
                // it here, same conditional-add pattern as trapTask/oasisScoutTask above, means
                // a Clear()+AccountInit (Restart, or a real relogin) re-arms the task if the
                // setting is still on - the in-memory coordinate queue is NOT preserved (still
                // TASK-INSTANCE-only, see CropOasisScanTask), so this restarts the scan from
                // the beginning rather than resuming mid-scan - safe but wasteful, same
                // trade-off already accepted elsewhere in this task's own design comments.
                var cropOasisScanTask = new CropOasisScanTask.Task(accountId, village);
                if (cropOasisScanTask.CanStart(context) && !taskManager.IsExist<CropOasisScanTask.Task>(accountId, village))
                {
                    taskManager.Add(cropOasisScanTask);
                }

                // 2026-12-06: park troops before the Sleep task / the offline hours (see ParkTroopsTask). Re-armed here
                // after every login / Restart (TaskManager.Clear() wipes it, CLAUDE.md rule 6).
                var parkTroopsTask = new ParkTroopsTask.Task(accountId, village);
                if (parkTroopsTask.CanStart(context) && !taskManager.IsExist<ParkTroopsTask.Task>(accountId, village))
                {
                    taskManager.Add(parkTroopsTask);
                }
            }
            var hasBuildJobVillagesSpec = new HasBuildJobVillagesSpec(accountId);
            var hasBuildJobVillages = context.Villages
                .WithSpecification(hasBuildJobVillagesSpec)
                .ToList();
            foreach (var village in hasBuildJobVillages)
            {
                var upgradeBuildingTask = new UpgradeBuildingTask.Task(accountId, village);
                if (!taskManager.IsExist<UpgradeBuildingTask.Task>(accountId, village))
                {
                    taskManager.Add(upgradeBuildingTask);
                }
            }
        }

        private void VillageTaskAddedHandler(VillageTaskAdded notification)
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            notification.Task.SetVillageName(context);
        }

        public void RegisterHandler<T>(Action<T> handleAction) where T : INotification
        {
            _connectableObservable.OfType<T>().Subscribe(handleAction);
        }

        public void RegisterCommand<T>(ReactiveCommand<T, Unit> command) where T : INotification
        {
            GetObservable<T>().InvokeCommand(command);
        }

        public IObservable<T> GetObservable<T>() where T : INotification
        {
            return _connectableObservable.OfType<T>();
        }
    }
}