using StronglyTypedIds;

#nullable disable

namespace MainCore.Entities
{
    // One row of the bot's OWN regular merchant routes (the "Routes" tab). Not the game's
    // Trade routes feature: the bot itself opens the Marketplace send form on a randomized
    // schedule (TradeRouteTask) and ships everything of the ticked resources that sits ABOVE
    // AbovePercent % of the source village's storage.
    //
    // Target is either one of the account's own villages (TargetVillageId > 0) or a foreign
    // coordinate (TargetVillageId == 0, TargetX/TargetY). Foreign targets have no storage
    // data, so they are protected by MaxPerShipment instead of a receiver-room check.
    public class TradeRoute
    {
        public int Id { get; set; }

        public int AccountId { get; set; }

        // Source village - the one whose Marketplace sends the merchants.
        public int VillageId { get; set; }

        // 0 = foreign coordinate target, otherwise the id of an own village.
        public int TargetVillageId { get; set; }

        public int TargetX { get; set; }
        public int TargetY { get; set; }

        // Everything above this share of the storage capacity is sent (1-99).
        public int AbovePercent { get; set; } = 80;

        public bool SendWood { get; set; } = true;
        public bool SendClay { get; set; } = true;
        public bool SendIron { get; set; } = true;
        public bool SendCrop { get; set; }

        // Upper cap of ONE shipment (sum of all resources). 0 = no cap. The Routes tab
        // requires a value > 0 for foreign targets.
        public long MaxPerShipment { get; set; }

        public int IntervalMinMinutes { get; set; } = 30;
        public int IntervalMaxMinutes { get; set; } = 60;

        public bool IsActive { get; set; } = true;

        public DateTime NextExecuteAt { get; set; } = DateTime.Now;

        public bool IsForeign => TargetVillageId <= 0;
    }

    [StronglyTypedId]
    public partial struct TradeRouteId
    { }
}
