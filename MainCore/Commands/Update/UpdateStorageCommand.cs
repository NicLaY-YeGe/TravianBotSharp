namespace MainCore.Commands.Update
{
    [Handler]
    public static partial class UpdateStorageCommand
    {
        public sealed record Command(AccountId AccountId, VillageId VillageId) : IAccountVillageCommand;

        private static async ValueTask HandleAsync(
            Command command,
            AppDbContext context,
            IChromeBrowser browser,
            ITaskManager taskManager,
            ITelegramNotifier telegramNotifier,
            ILogger logger
            )
        {
            await Task.CompletedTask;
            var (accountId, villageId) = command;

            var dto = Get(browser.Html);
            context.UpdateStorage(villageId, dto);

            // Checked on every visit (dorf1/dorf2 is loaded constantly during normal
            // operation), which is far more responsive than waiting on a village-list
            // refresh for the "under attack" flag.
            var village = context.Villages.FirstOrDefault(x => x.Id == villageId.Value);
            if (village is not null)
            {
                var wasUnderAttack = village.IsUnderAttack;
                var attackSeconds = MovementsParser.GetIncomingAttackSeconds(browser.Html);
                var isUnderAttack = attackSeconds is not null;

                if (village.IsUnderAttack != isUnderAttack)
                {
                    village.IsUnderAttack = isUnderAttack;
                    context.SaveChanges();
                }

                if (isUnderAttack && !wasUnderAttack)
                {
                    var telegramSetting = telegramNotifier.Get(accountId);
                    if (telegramSetting.NotifyOnAttack)
                    {
                        var username = context.Accounts.FirstOrDefault(x => x.Id == accountId.Value)?.Username ?? $"{accountId}";
                        await telegramNotifier.NotifyAsync(accountId, $"\U0001F6A8 {username} - {village.Name} saldiri altinda! ({attackSeconds}s)");
                    }

                    var dodgeTask = new DodgeTroopTask.Task(accountId, villageId);
                    if (dodgeTask.CanStart(context) && !taskManager.IsExist<DodgeTroopTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(dodgeTask);
                    }

                    var counterStrikeTask = new CounterStrikePlanTask.Task(accountId, villageId);
                    if (counterStrikeTask.CanStart(context) && !taskManager.IsExist<CounterStrikePlanTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(counterStrikeTask);
                    }

                    var defendDonateTask = new DefendDonateTask.Task(accountId, villageId);
                    if (defendDonateTask.CanStart(context) && !taskManager.IsExist<DefendDonateTask.Task>(accountId, villageId))
                    {
                        taskManager.Add(defendDonateTask);
                    }
                }
            }

            var task = new NpcTask.Task(accountId, villageId);
            if (task.CanStart(context) && !taskManager.IsExist<NpcTask.Task>(accountId, villageId))
            {
                taskManager.Add(task);
            }

            // 2026-11-10: independent of the NPC exchange above. CanStart holds the "not again before" memory.
            var buyCropTask = new BuyCropTask.Task(accountId, villageId);
            if (buyCropTask.CanStart(context) && !taskManager.IsExist<BuyCropTask.Task>(accountId, villageId))
            {
                taskManager.Add(buyCropTask);
            }

            // 2026-11-13: share-based troop training (separate from TrainTroopTask). CanStart holds the trigger (stock
            // above the construction reserve) and the "not again before" memory.
            var shareTrainTask = new ShareTrainTask.Task(accountId, villageId);
            if (shareTrainTask.CanStart(context) && !taskManager.IsExist<ShareTrainTask.Task>(accountId, villageId))
            {
                taskManager.Add(shareTrainTask);
            }

            var sendCropTask = new SendCropTask.Task(accountId, villageId);
            if (sendCropTask.CanStart(context) && !taskManager.IsExist<SendCropTask.Task>(accountId, villageId))
            {
                taskManager.Add(sendCropTask);
            }

            var balanceResourceTask = new BalanceResourceTask.Task(accountId, villageId);
            if (balanceResourceTask.CanStart(context) && !taskManager.IsExist<BalanceResourceTask.Task>(accountId, villageId))
            {
                taskManager.Add(balanceResourceTask);
            }

            var smithyUpgradeTask = new SmithyUpgradeTask.Task(accountId, villageId);
            if (smithyUpgradeTask.CanStart(context) && !taskManager.IsExist<SmithyUpgradeTask.Task>(accountId, villageId))
            {
                taskManager.Add(smithyUpgradeTask);
            }

            var demolishTask = new DemolishTask.Task(accountId, villageId);
            if (demolishTask.CanStart(context) && !taskManager.IsExist<DemolishTask.Task>(accountId, villageId))
            {
                taskManager.Add(demolishTask);
            }

            var smallCelebrationTask = new SmallCelebrationTask.Task(accountId, villageId);
            if (smallCelebrationTask.CanStart(context) && !taskManager.IsExist<SmallCelebrationTask.Task>(accountId, villageId))
            {
                taskManager.Add(smallCelebrationTask);
            }

            var overflowToHammerTask = new OverflowToHammerTask.Task(accountId, villageId);
            if (overflowToHammerTask.CanStart(context) && !taskManager.IsExist<OverflowToHammerTask.Task>(accountId, villageId))
            {
                taskManager.Add(overflowToHammerTask);
            }

            var autoSettleTask = new AutoSettleTask.Task(accountId, villageId);
            if (autoSettleTask.CanStart(context) && !taskManager.IsExist<AutoSettleTask.Task>(accountId, villageId))
            {
                taskManager.Add(autoSettleTask);
            }

            // Raid List: unlike every task above (one instance per village, gated by
            // IsExist<T>(accountId, villageId)), a village can have many raid rows, each on its
            // own independent schedule - so existence has to be checked per ROW (EntryId), not
            // per village. Rows are re-added here at their persisted NextExecuteAt if missing
            // from the queue (covers both a fresh app start and a brand-new row the user just
            // added), and RaidListTask reschedules/removes itself from then on - see its
            // comments for why no further bootstrapping is needed after this.
            var queuedRaidEntryIds = taskManager.GetTaskList(accountId)
                .OfType<RaidListTask.Task>()
                .Where(x => x.VillageId == villageId)
                .Select(x => x.EntryId.Value)
                .ToHashSet();
            var activeRaidEntries = context.RaidListEntries
                .Where(x => x.VillageId == villageId.Value && x.IsActive)
                .ToList();
            foreach (var raidEntry in activeRaidEntries)
            {
                if (queuedRaidEntryIds.Contains(raidEntry.Id)) continue;
                var raidTask = new RaidListTask.Task(accountId, villageId, new RaidListEntryId(raidEntry.Id))
                {
                    ExecuteAt = raidEntry.NextExecuteAt,
                };
                taskManager.Add(raidTask);
            }

            // Routes tab: same per-row bootstrap as the raid rows above.
            var queuedRouteIds = taskManager.GetTaskList(accountId)
                .OfType<TradeRouteTask.Task>()
                .Where(x => x.VillageId == villageId)
                .Select(x => x.RouteId.Value)
                .ToHashSet();
            var activeRoutes = context.TradeRoutes
                .Where(x => x.VillageId == villageId.Value && x.IsActive)
                .ToList();
            foreach (var route in activeRoutes)
            {
                if (queuedRouteIds.Contains(route.Id)) continue;
                taskManager.Add(new TradeRouteTask.Task(accountId, villageId, new TradeRouteId(route.Id))
                {
                    ExecuteAt = route.NextExecuteAt,
                });
            }

            SupplyFromHammerTask.RequestIfNeeded(context, accountId, villageId, taskManager, logger);
            SupplyForSettleTask.RequestIfNeeded(context, accountId, villageId, taskManager, logger);
        }

        private static StorageDto Get(HtmlDocument doc)
        {
            var storage = new StorageDto()
            {
                Wood = StorageParser.GetWood(doc),
                Clay = StorageParser.GetClay(doc),
                Iron = StorageParser.GetIron(doc),
                Crop = StorageParser.GetCrop(doc),
                FreeCrop = StorageParser.GetFreeCrop(doc),
                Warehouse = StorageParser.GetWarehouseCapacity(doc),
                Granary = StorageParser.GetGranaryCapacity(doc)
            };
            return storage;
        }

        private static void UpdateStorage(this AppDbContext context, VillageId villageId, StorageDto dto)
        {
            var dbStorage = context.Storages
                .Where(x => x.VillageId == villageId.Value)
                .FirstOrDefault();

            if (dbStorage is null)
            {
                var storage = dto.ToEntity(villageId);
                context.Add(storage);
            }
            else
            {
                dto.To(dbStorage);
            }

            context.SaveChanges();
        }
    }
}