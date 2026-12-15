namespace MainCore.Commands.UI.Misc
{
    [Handler]
    public static partial class SaveVillageSettingCommand
    {
        public sealed record Command(AccountId AccountId, VillageId VillageId, Dictionary<VillageSettingEnums, int> Settings) : IAccountVillageCommand
        {
            public void Deconstruct(out AccountId accountId, out VillageId villageId) => (accountId, villageId) = (AccountId, VillageId);
        }

        private static async ValueTask HandleAsync(
            Command command,
            AppDbContext context,
            ITaskManager taskManager
            )
        {
            await Task.CompletedTask;
            var (accountId, villageId, settings) = command;
            if (settings.Count == 0) return;

            foreach (var setting in settings)
            {
                context.VillagesSetting
                    .Where(x => x.VillageId == villageId.Value)
                    .Where(x => x.Setting == setting.Key)
                    .ExecuteUpdate(x => x.SetProperty(x => x.Value, setting.Value));
            }

            if (settings.ContainsKey(VillageSettingEnums.Tribe))
            {
                var tribe = (TribeEnums)settings[VillageSettingEnums.Tribe];

                var wallBuilding = context.Buildings
                    .Where(x => x.VillageId == villageId.Value)
                    .Where(x => x.Location == 40)
                    .FirstOrDefault();
                var wall = tribe.GetWall();
                if (wallBuilding is not null && wallBuilding.Type != wall)
                {
                    wallBuilding.Type = wall;
                    context.SaveChanges();
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.CompleteImmediately))
            {
                if (settings[VillageSettingEnums.CompleteImmediately] == 1)
                {
                    var task = new CompleteImmediatelyTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<CompleteImmediatelyTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<CompleteImmediatelyTask.Task>(accountId, villageId);
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.TrainTroopEnable))
            {
                if (settings[VillageSettingEnums.TrainTroopEnable] == 1)
                {
                    var task = new TrainTroopTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<TrainTroopTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<TrainTroopTask.Task>(accountId, villageId);
                }
            }

            // 2026-11-13: mode switch old training <-> share training. The settings of the mode that is switched off stay
            // untouched, only its queued task goes; the other one is queued when its CanStart passes.
            if (settings.ContainsKey(VillageSettingEnums.TrainShareEnable))
            {
                if (settings[VillageSettingEnums.TrainShareEnable] == 1)
                {
                    taskManager.Remove<TrainTroopTask.Task>(accountId, villageId);
                    MainCore.Commands.Features.ShareTrain.ShareTrainMemory.Clear(villageId.Value);
                    var task = new ShareTrainTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<ShareTrainTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<ShareTrainTask.Task>(accountId, villageId);
                    var task = new TrainTroopTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<TrainTroopTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.AutoNPCEnable))
            {
                if (settings[VillageSettingEnums.AutoNPCEnable] == 1)
                {
                    var task = new NpcTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<NpcTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<NpcTask.Task>(accountId, villageId);
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.BuyCropEnable))
            {
                if (settings[VillageSettingEnums.BuyCropEnable] == 1)
                {
                    var task = new BuyCropTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<BuyCropTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<BuyCropTask.Task>(accountId, villageId);
                }
            }

            // 2026-12-15: a saved Oasis scout setting (distance, power limits, amounts) can change which oases are sendable.
            if (settings.ContainsKey(VillageSettingEnums.EnableOasisScout))
            {
                MainCore.Commands.Features.OasisScout.OasisScoutMemory.Clear(villageId.Value);
            }

            // 2026-12-06: Park troops before sleep / offline hours. Switched off = the queued task goes (rule 19) and its
            // memory with it; switched on = queued when the setting is usable. A changed coordinate / slot / lead is read
            // by the task itself at its next run.
            if (settings.ContainsKey(VillageSettingEnums.ParkTroopsEnable))
            {
                if (settings[VillageSettingEnums.ParkTroopsEnable] == 1)
                {
                    var task = new ParkTroopsTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<ParkTroopsTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<ParkTroopsTask.Task>(accountId, villageId);
                    MainCore.Commands.Features.ParkTroops.ParkTroopsMemory.Clear(villageId.Value);
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.AutoRefreshEnable))
            {
                if (settings[VillageSettingEnums.AutoRefreshEnable] == 1)
                {
                    var task = new UpdateVillageTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<UpdateVillageTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<UpdateVillageTask.Task>(accountId, villageId);
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.CropScanEnable))
            {
                if (settings[VillageSettingEnums.CropScanEnable] == 1)
                {
                    // Deliberately no CanStart/IsExist guard bypass here beyond the usual
                    // pattern - if a scan is already running (IsExist true), ticking the
                    // checkbox again does nothing, same as every other one-shot/toggle task in
                    // this method. The task itself removes itself from the queue on completion
                    // (see CropOasisScanTask), so re-ticking after a finished scan starts a new
                    // one with whatever parameters are currently saved.
                    var task = new CropOasisScanTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<CropOasisScanTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<CropOasisScanTask.Task>(accountId, villageId);
                }
            }

            // 2026-11-24: Auto settle switched off = the village no longer asks siblings for resources. Reset its
            // NeedExpansion* snapshot and drop the Supply-for-settle tasks already queued for it.
            if (settings.TryGetValue(VillageSettingEnums.AutoSettleEnable, out var autoSettle) && autoSettle == 0)
            {
                SupplyForSettleTask.ClearNeed(context, villageId);
                var queued = taskManager.GetTaskList(accountId)
                    .OfType<SupplyForSettleTask.Task>()
                    .Where(x => x.TargetVillageId == villageId)
                    .ToList();
                foreach (var supplyTask in queued)
                {
                    taskManager.Remove(accountId, supplyTask);
                }
            }

            if (settings.ContainsKey(VillageSettingEnums.AutoClaimQuestEnable))
            {
                if (settings[VillageSettingEnums.AutoClaimQuestEnable] == 1)
                {
                    var task = new ClaimQuestTask.Task(accountId, villageId);
                    if (task.CanStart(context) && !taskManager.IsExist<ClaimQuestTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(task);
                    }
                }
                else
                {
                    taskManager.Remove<ClaimQuestTask.Task>(accountId, villageId);
                }
            }
        }
    }
}