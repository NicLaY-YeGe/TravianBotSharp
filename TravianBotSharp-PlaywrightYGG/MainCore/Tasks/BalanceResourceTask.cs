using MainCore.Commands.Features.Scheduling;
using MainCore.Commands.Features.SendResource;
using MainCore.Commands.UI.Misc;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    [Handler]
    public static partial class BalanceResourceTask
    {
        // This task runs on a SOURCE village that has AutoBalanceEnable = true.
        // Every time this village's storage is refreshed, we check if wood/clay/iron
        // (against Warehouse capacity) or crop (against Granary capacity) is close to
        // overflowing; if so, we look for another AutoBalanceEnable village of the same
        // account with room for them, and use every free merchant we have (via the "+"
        // buttons, one click = one merchant's worth) split across whichever of those
        // resources are overflowing.
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Balance resources";

            public override bool CanStart(AppDbContext context)
            {
                var enabled = context.BooleanByName(VillageId, VillageSettingEnums.AutoBalanceEnable);
                if (!enabled) return false;

                // 2026-12-01: a village that just reported "no free merchants" is not queued again for a few minutes.
                if (MerchantBusyMemory.IsBusy(VillageId, DateTime.Now)) return false;

                var overflowing = GetOverflowingResources(context, VillageId);
                if (overflowing.Count == 0) return false;

                var target = GetBestTarget(context, AccountId, VillageId, overflowing);
                return target is not null;
            }
        }

        private static readonly string[] ResourceTypes = ["wood", "clay", "iron", "crop"];

        private static long GetAmount(Storage storage, string resourceType) => resourceType switch
        {
            "wood" => storage.Wood,
            "clay" => storage.Clay,
            "iron" => storage.Iron,
            "crop" => storage.Crop,
            _ => 0,
        };

        // wood/clay/iron all share the Warehouse capacity, crop uses the Granary.
        private static long GetCapacity(Storage storage, string resourceType) =>
            resourceType == "crop" ? storage.Granary : storage.Warehouse;

        // How much of this resource is spare to send away, i.e. the amount above the
        // "drain down to X%" level - NOT the whole warehouse. This is what stops the bot
        // from emptying the source village completely.
        // 2026-11-25: and never into the cost of the village's own waiting build job (OutgoingFloorRules).
        private static long GetSourceSurplus(Storage storage, string resourceType, int targetPercent, long[] floor)
        {
            var capacity = GetCapacity(storage, resourceType);
            if (capacity <= 0) return 0;

            var downTo = capacity * targetPercent / 100;
            var current = GetAmount(storage, resourceType);
            return OutgoingFloorRules.Sendable(Math.Max(0, current - downTo), current, OutgoingFloorRules.FloorOf(floor, resourceType));
        }

        // Resource types currently at/above the overflow threshold, most-full first.
        private static List<string> GetOverflowingResources(AppDbContext context, VillageId villageId)
        {
            var storage = context.Storages.FirstOrDefault(x => x.VillageId == villageId.Value);
            if (storage is null) return [];

            var overflowPercent = context.ByName(villageId, VillageSettingEnums.AutoBalanceOverflowPercent);

            return ResourceTypes
                .Select(r => new { Type = r, Percent = GetCapacity(storage, r) <= 0 ? 0 : GetAmount(storage, r) * 100f / GetCapacity(storage, r) })
                .Where(x => x.Percent >= overflowPercent)
                .OrderByDescending(x => x.Percent)
                .Select(x => x.Type)
                .ToList();
        }

        // 2026-11-15: the percent at which the RECEIVER would start sending resources away itself (its own
        // Auto balance overflow percent and, unless it is the hammer village, its Overflow to hammer percent).
        // A shipment must stop below it, otherwise the receiver ships the load straight back (live log 2026-11-15:
        // ~20 shipments of 20-33k crop between two villages). See ReceiveRoomRules.
        private static int GetReceiverCeilingPercent(AppDbContext context, AccountId accountId, VillageId receiverId)
        {
            var hammerId = context.ByName(accountId, AccountSettingEnums.HammerVillageId);
            var sendsToHammer = hammerId > 0
                && hammerId != receiverId.Value
                && context.BooleanByName(receiverId, VillageSettingEnums.OverflowToHammerEnable);

            return ReceiveRoomRules.CeilingPercent(
                context.BooleanByName(receiverId, VillageSettingEnums.AutoBalanceEnable),
                context.ByName(receiverId, VillageSettingEnums.AutoBalanceOverflowPercent),
                sendsToHammer,
                context.ByName(receiverId, VillageSettingEnums.OverflowToHammerPercent));
        }

        // The AutoBalanceEnable village (other than the source) with the most combined free
        // room across the resources we're trying to offload. "Room" stops below the receiver's own
        // outgoing threshold (2026-11-15), not at its full capacity.
        private static VillageId? GetBestTarget(AppDbContext context, AccountId accountId, VillageId sourceVillageId, List<string> resources)
        {
            var candidates = context.Villages
                .Where(x => x.AccountId == accountId.Value)
                .Where(x => x.Id != sourceVillageId.Value)
                // 2026-11-26: never ship into a village that is about to be attacked (AttackedReceiverGuard).
                .Where(x => !x.IsUnderAttack)
                .Select(x => x.Id)
                .AsEnumerable()
                .Select(id => new VillageId(id))
                .Where(id => context.BooleanByName(id, VillageSettingEnums.AutoBalanceEnable))
                .ToList();

            VillageId? bestId = null;
            long bestRoom = 0;

            foreach (var id in candidates)
            {
                var storage = context.Storages.FirstOrDefault(s => s.VillageId == id.Value);
                if (storage is null) continue;

                var ceilingPercent = GetReceiverCeilingPercent(context, accountId, id);
                var room = resources.Sum(r => ReceiveRoomRules.Room(GetCapacity(storage, r), GetAmount(storage, r), ceilingPercent));
                if (room <= 0) continue;

                if (bestId is null || room > bestRoom)
                {
                    bestId = id;
                    bestRoom = room;
                }
            }

            return bestId;
        }

        // 2026-10-25, user request: shipments are multiples of one merchant's load (750), rounded
        // DOWN (this is a surplus send - never more than asked). Was: nearest 100 with +/-3% jitter.
        private static long RoundHumanLike(double raw)
        {
            return MerchantAmountRules.RoundDown(raw);
        }

        // Splits totalToSend across "resources" proportional to each one's weight (how much
        // surplus it has), capped individually by maxPerResource (target's room, source's
        // surplus). Only resources already in "resources" (i.e. actually overflowing) get
        // anything - everything else is left untouched.
        private static Dictionary<string, long> DistributeProportionally(
            List<string> resources,
            Dictionary<string, long> weights,
            Dictionary<string, long> maxPerResource,
            long totalToSend)
        {
            var result = new Dictionary<string, long>();
            var totalWeight = resources.Sum(r => weights.GetValueOrDefault(r, 0));
            if (totalWeight <= 0 || totalToSend <= 0) return result;

            foreach (var resource in resources)
            {
                var weight = weights.GetValueOrDefault(resource, 0);
                if (weight <= 0) continue;

                var rawShare = (double)totalToSend * weight / totalWeight;
                var cap = maxPerResource.GetValueOrDefault(resource, 0);
                var capped = Math.Min(rawShare, cap);

                var amount = RoundHumanLike(capped);
                if (amount > 0) result[resource] = amount;
            }

            return result;
        }

        private static Result Defer(Task task, ILogger logger, string reason)
        {
            task.ExecuteAt = DateTime.Now.AddMinutes(Random.Shared.Next(20, 31));
            logger.Information("Balance resources in {VillageId}: nothing to send ({Reason}), next look at {Time:HH:mm}.", task.VillageId, reason, task.ExecuteAt);
            return Result.Ok();
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ToSendResourcePageCommand.Handler toSendResourcePageCommand,
            SendResourceCommand.Handler sendResourceCommand,
            SaveVillageSettingCommand.Handler saveVillageSettingCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var overflowing = GetOverflowingResources(context, task.VillageId);
            // 2026-10-26 (live log 2026-10-26: 9 silent "failed / Bot skip" in TS-3202): these early exits were
            // Skip.Error with ExecuteAt unchanged and UpdateStorageCommand re-adds the task after every
            // storage update. Now they say why and move the task out (same pattern as Overflow to hammer).
            if (overflowing.Count == 0) return Defer(task, logger, "no resource is above the overflow percent");

            var targetId = GetBestTarget(context, task.AccountId, task.VillageId, overflowing);
            if (targetId is null) return Defer(task, logger, "no village has room for the surplus");

            var targetVillage = context.Villages.FirstOrDefault(x => x.Id == targetId.Value.Value);
            if (targetVillage is null) return Defer(task, logger, "the target village was not found");

            var pageResult = await toSendResourcePageCommand.HandleAsync(new(task.VillageId), cancellationToken);
            if (pageResult.IsFailed)
            {
                if (pageResult.HasError<MissingBuilding>())
                {
                    var settings = new Dictionary<VillageSettingEnums, int>() {
                        { VillageSettingEnums.AutoBalanceEnable, 0 }
                    };
                    await saveVillageSettingCommand.HandleAsync(new(task.AccountId, task.VillageId, settings), cancellationToken);
                    logger.Warning("No marketplace in this village, disabling auto balance.");
                    return Skip.Error.WithErrors(pageResult.Errors);
                }
                if (pageResult.HasError<Cancel>()) return pageResult;
                // Secondary task: a page problem must not Stop/pause the account (CLAUDE.md rule 4).
                task.ExecuteAt = DateTime.Now.AddMinutes(Random.Shared.Next(3, 6));
                logger.Warning("Balance resources in {VillageId}: could not open the send page, retrying at {Time:HH:mm}.", task.VillageId, task.ExecuteAt);
                return Result.Ok();
            }

            var freeMerchants = SendResourceParser.GetFreeMerchants(browser.Html);
            if (freeMerchants <= 0)
            {
                // Nothing we can do this cycle - not an error, we'll check again next visit.
                var busyUntil = DateTime.Now.AddSeconds(MerchantBusyMemory.Seconds(Random.Shared));
                MerchantBusyMemory.Block(task.VillageId, busyUntil);
                logger.Information("No free merchants in {VillageId}, skipping balance, not looking again before {Time:HH:mm}.", task.VillageId, busyUntil);
                return Result.Ok();
            }

            var capacity = SendResourceParser.GetMerchantCapacity(browser.Html);
            if (capacity <= 0) capacity = 1;
            var totalToSend = (long)freeMerchants * capacity;

            var targetStorage = context.Storages.FirstOrDefault(x => x.VillageId == targetVillage.Id);
            var sourceStorage = context.Storages.FirstOrDefault(x => x.VillageId == task.VillageId.Value);
            var targetPercent = context.ByName(task.VillageId, VillageSettingEnums.AutoBalanceTargetPercent);
            var receiverCeilingPercent = GetReceiverCeilingPercent(context, task.AccountId, targetId.Value);

            var ownFloor = sourceStorage is null
                ? new long[4]
                : OutgoingFloorRules.Floor(sourceStorage.Warehouse, sourceStorage.Granary, ConstructionNeed.GetWaiting(task.VillageId));
            if (ownFloor.Any(x => x > 0))
            {
                logger.Information("Balance resources in {VillageId}: keeping {Floor} (wood/clay/iron/crop) for the build job that waits for resources.", task.VillageId, string.Join("/", ownFloor));
            }

            var weights = new Dictionary<string, long>();
            var maxPerResource = new Dictionary<string, long>();
            foreach (var resource in overflowing)
            {
                var room = targetStorage is null ? long.MaxValue : ReceiveRoomRules.Room(GetCapacity(targetStorage, resource), GetAmount(targetStorage, resource), receiverCeilingPercent);
                var surplus = sourceStorage is null ? 0 : GetSourceSurplus(sourceStorage, resource, targetPercent, ownFloor);

                weights[resource] = surplus;
                maxPerResource[resource] = Math.Min(room, surplus);
            }

            var amounts = DistributeProportionally(overflowing, weights, maxPerResource, totalToSend);
            if (amounts.Values.Sum() <= 0) return Defer(task, logger, "the surplus or the target's free room (up to its own overflow percent) is below one merchant load");

            var sendResult = await sendResourceCommand.HandleAsync(new(task.VillageId, targetId.Value, amounts), cancellationToken);
            // SendResourceCommand already classifies its failures (Skip for form problems, Cancel for
            // pause) - re-wrapping as Stop would pause the whole account over one missed transfer.
            if (sendResult.IsFailed) return sendResult;

            // 2026-12-16 (live log 09:09:03-09:09:36): village 32765 sent crop=750 five times in 33 s - Balance and Overflow queued
            // each other again right after every send (UpdateStorageCommand re-adds both after the next page load and CanStart only
            // sees stock; the receiver's stored stock does not include what is already on the way). Same remedy as "no free
            // merchants": this village is not queued again for 2-4 minutes after a send.
            MerchantBusyMemory.Block(task.VillageId, DateTime.Now.AddSeconds(Random.Shared.Next(120, 241)));

            return Result.Ok();
        }
    }
}
