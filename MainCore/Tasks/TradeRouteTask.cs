using MainCore.Commands.Features.Scheduling;
using MainCore.Commands.Features.SendResource;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // The bot's own regular merchant route (Routes tab, see TradeRoute). One task per ROW (the
    // Key carries the route id), like RaidListTask. Every run: read the source storage, ship
    // what sits above the route's percent, then book the next run at now + random(min, max)
    // and persist it in TradeRoute.NextExecuteAt (UpdateStorageCommand re-adds missing rows
    // after a restart).
    //
    // Secondary task: never Retry/Stop - every outcome sets ExecuteAt first (CLAUDE.md rule 16)
    // and returns Ok / Skip. Shipping rules: rule 26 (OutgoingFloorRules keeps what a waiting
    // build job needs), rule 27 (no shipping into an IsUnderAttack own village -
    // AttackedReceiverGuard), rule 20 (own receiver: ReceiveRoomRules.Room), rule 28
    // (MerchantBusyMemory). Foreign targets have no storage data: the per-shipment cap is
    // their only limit.
    [Handler]
    public static partial class TradeRouteTask
    {
        public sealed class Task : VillageTask
        {
            public TradeRouteId RouteId { get; }

            public Task(AccountId accountId, VillageId villageId, TradeRouteId routeId) : base(accountId, villageId)
            {
                RouteId = routeId;
            }

            protected override string TaskName => "Trade route";

            public override string Key => $"{AccountId}-{VillageId}-route-{RouteId}";
        }

        private static long Amount(Storage storage, string resource) => resource switch
        {
            "wood" => storage.Wood,
            "clay" => storage.Clay,
            "iron" => storage.Iron,
            "crop" => storage.Crop,
            _ => 0,
        };

        private static long Capacity(Storage storage, string resource) => resource == "crop" ? storage.Granary : storage.Warehouse;

        private static List<string> Resources(TradeRoute route)
        {
            var list = new List<string>();
            if (route.SendWood) list.Add("wood");
            if (route.SendClay) list.Add("clay");
            if (route.SendIron) list.Add("iron");
            if (route.SendCrop) list.Add("crop");
            return list;
        }

        private static Result Book(Task task, TradeRoute route, AppDbContext context, ILogger logger, DateTime at, string reason)
        {
            route.NextExecuteAt = at;
            context.SaveChanges();
            task.ExecuteAt = at;
            logger.Information("Trade route {RouteId} in {VillageId}: {Reason}, next look at {Time:HH:mm}.", task.RouteId, task.VillageId, reason, at);
            return Result.Ok();
        }

        private static DateTime NextInterval(TradeRoute route)
        {
            var min = Math.Max(1, route.IntervalMinMinutes);
            var max = Math.Max(min, route.IntervalMaxMinutes);
            return DateTime.Now.AddSeconds(Random.Shared.Next(min * 60, max * 60 + 1));
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ToSendResourcePageCommand.Handler toSendResourcePageCommand,
            SendResourceCommand.Handler sendResourceCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var route = context.TradeRoutes.FirstOrDefault(x => x.Id == task.RouteId.Value);
            // Deleted or paused while queued: ExecuteAt stays unchanged, the task is dropped (rule 16).
            if (route is null || !route.IsActive) return Result.Ok();

            var retryAt = DateTime.Now.AddMinutes(Random.Shared.Next(10, 16));

            if (MerchantBusyMemory.IsBusy(task.VillageId, DateTime.Now))
                return Book(task, route, context, logger, DateTime.Now.AddSeconds(MerchantBusyMemory.Seconds(Random.Shared)), "the merchants of this village are busy");

            var source = context.Storages.FirstOrDefault(x => x.VillageId == task.VillageId.Value);
            if (source is null) return Book(task, route, context, logger, retryAt, "the storage of the source village is not known yet");

            var room = new Dictionary<string, long>();
            if (!route.IsForeign)
            {
                var targetId = new VillageId(route.TargetVillageId);
                var target = context.Villages.FirstOrDefault(x => x.Id == targetId.Value && x.AccountId == task.AccountId.Value);
                if (target is null) return Book(task, route, context, logger, retryAt, "the target village was not found");
                if (AttackedReceiverGuard.IsUnderAttack(context, targetId))
                    return Book(task, route, context, logger, retryAt, "the target village is under attack - nothing is shipped into it");

                var targetStorage = context.Storages.FirstOrDefault(x => x.VillageId == targetId.Value);
                if (targetStorage is not null)
                {
                    var ceiling = ReceiveRoomRules.CeilingPercent(
                        context.BooleanByName(targetId, VillageSettingEnums.AutoBalanceEnable),
                        context.ByName(targetId, VillageSettingEnums.AutoBalanceOverflowPercent),
                        context.BooleanByName(targetId, VillageSettingEnums.OverflowToHammerEnable),
                        context.ByName(targetId, VillageSettingEnums.OverflowToHammerPercent));
                    foreach (var resource in OutgoingFloorRules.ResourceTypes)
                        room[resource] = ReceiveRoomRules.Room(Capacity(targetStorage, resource), Amount(targetStorage, resource), ceiling);
                }
            }

            var floor = OutgoingFloorRules.Floor(source.Warehouse, source.Granary, ConstructionNeed.GetWaiting(task.VillageId));
            var surplus = new Dictionary<string, long>();
            foreach (var resource in Resources(route))
            {
                var value = TradeRouteRules.Surplus(Capacity(source, resource), Amount(source, resource), route.AbovePercent, OutgoingFloorRules.FloorOf(floor, resource));
                if (value >= MerchantAmountRules.LoadPerMerchant) surplus[resource] = value;
            }
            if (surplus.Count == 0)
                return Book(task, route, context, logger, NextInterval(route), $"nothing above {route.AbovePercent} % worth a merchant load");

            var pageResult = await toSendResourcePageCommand.HandleAsync(new(task.VillageId), cancellationToken);
            if (pageResult.IsFailed)
            {
                if (pageResult.HasError<Cancel>()) return pageResult;
                if (pageResult.HasError<MissingBuilding>())
                {
                    logger.Warning("No marketplace in {VillageId}, trade route {RouteId} cannot send.", task.VillageId, task.RouteId);
                    return Book(task, route, context, logger, DateTime.Now.AddHours(1), "no marketplace in the source village");
                }
                return Book(task, route, context, logger, DateTime.Now.AddMinutes(Random.Shared.Next(3, 6)), "could not open the send page");
            }

            var freeMerchants = SendResourceParser.GetFreeMerchants(browser.Html);
            if (freeMerchants <= 0)
            {
                var busyUntil = DateTime.Now.AddSeconds(MerchantBusyMemory.Seconds(Random.Shared));
                MerchantBusyMemory.Block(task.VillageId, busyUntil);
                return Book(task, route, context, logger, busyUntil, "no free merchants");
            }

            var capacity = SendResourceParser.GetMerchantCapacity(browser.Html);
            if (capacity <= 0) capacity = 1;

            var amounts = TradeRouteRules.Plan(surplus, room, (long)freeMerchants * capacity, route.MaxPerShipment);
            if (amounts.Count == 0)
                return Book(task, route, context, logger, NextInterval(route), "nothing to send (receiver room, cap or free merchants below one load)");

            // Book the next run BEFORE sending so every exit below leaves a valid ExecuteAt.
            var next = NextInterval(route);
            route.NextExecuteAt = next;
            context.SaveChanges();
            task.ExecuteAt = next;

            var command = new SendResourceCommand.Command(task.VillageId, new VillageId(route.TargetVillageId), amounts)
            {
                TargetCoordinates = route.IsForeign ? (route.TargetX, route.TargetY) : null,
            };
            var sendResult = await sendResourceCommand.HandleAsync(command, cancellationToken);
            if (sendResult.IsFailed)
            {
                if (sendResult.HasError<Cancel>()) return sendResult;
                return Book(task, route, context, logger, retryAt, "the shipment failed");
            }

            logger.Information("Trade route {RouteId} in {VillageId}: shipped {Plan}, next at {Time:HH:mm}.",
                task.RouteId, task.VillageId, string.Join(", ", amounts.Select(x => $"{x.Key}={x.Value}")), next);
            return Result.Ok();
        }
    }
}
