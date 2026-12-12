namespace MainCore.Commands.Features.OasisScout
{
    // Pure rules of Oasis scout (no browser, no database) so they can be tested in the pure harness.
    public static class OasisScoutRules
    {
        // 2026-11-25: a run that finds no usable oasis report costs two page loads in the single account queue
        // (every 12-15 minutes in the 2026-11-25 log). The surrounding page only changes when somebody plunders
        // an oasis nearby, so an empty run waits at least this long (the configured interval still wins when longer).
        public const int EmptyRunMinMinutes = 30;
        public const int EmptyRunJitterMaxMinutes = 10;

        // 2026-12-12 (live log: 39 of 42 troop sends failed with "needs 324-438, has 65-237"): Raid list uses the same slot, so
        // fewer troops are home than the random amount. Send what is at home when that is still at least the configured
        // minimum; 0 = too few, nothing is sent (and the caller stops asking for this slot in the same run).
        public static long TroopsToSend(long wanted, long floor, long available)
        {
            if (wanted <= 0 || available <= 0) return 0;
            if (available >= wanted) return wanted;
            return available >= Math.Max(floor, 1) ? available : 0;
        }

        public static DateTime ParkEmptyRun(DateTime now, DateTime scheduled, int jitterMinutes)
        {
            var jitter = Math.Clamp(jitterMinutes, 0, EmptyRunJitterMaxMinutes);
            var earliest = now.AddMinutes(EmptyRunMinMinutes + jitter);
            return scheduled > earliest ? scheduled : earliest;
        }
    }
}
