namespace MainCore.Commands.Features.SendResource
{
    // Pure maths of the Routes tab ("send everything above X % of the storage").
    public static class TradeRouteRules
    {
        public const int MinPercent = 1;
        public const int MaxPercent = 99;

        public static int ClampPercent(int percent) => Math.Min(Math.Max(percent, MinPercent), MaxPercent);

        // What sits above the keep line (capacity * percent / 100, rounded up so the village
        // really stays at or above the percent), minus what a waiting build job needs (floor).
        public static long Surplus(long capacity, long stock, int abovePercent, long floor)
        {
            if (capacity <= 0) return 0;
            var keep = (capacity * ClampPercent(abovePercent) + 99) / 100;
            return OutgoingFloorRules.Sendable(stock - keep, stock, floor);
        }

        // Builds the shipment: biggest surplus first, every resource limited by the receiver's
        // free room, rounded down to whole merchant loads, the sum limited by the merchants that
        // are free right now and by the per-shipment cap (0 = none).
        public static Dictionary<string, long> Plan(
            IReadOnlyDictionary<string, long> surplus,
            IReadOnlyDictionary<string, long> room,
            long freeMerchantsTotal,
            long maxPerShipment)
        {
            var result = new Dictionary<string, long>();
            var remaining = freeMerchantsTotal;
            if (maxPerShipment > 0) remaining = Math.Min(remaining, maxPerShipment);
            remaining = MerchantAmountRules.RoundDown(remaining);

            foreach (var (resource, available) in surplus.OrderByDescending(x => x.Value))
            {
                if (remaining < MerchantAmountRules.LoadPerMerchant) break;

                var limit = Math.Min(available, room.TryGetValue(resource, out var r) ? r : long.MaxValue);
                var amount = Math.Min(MerchantAmountRules.RoundDown(limit), remaining);
                if (amount <= 0) continue;

                result[resource] = amount;
                remaining -= amount;
            }

            return result;
        }
    }
}
