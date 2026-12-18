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

        // 2026-12-15 (live log 2026-12-15 09:00-10:19): every run re-opened the map tile of oases it already knew were not
        // sendable ((75|47) 4x, (72|33) 2x, ~5 s each in the single account queue). What a skip means decides how long it holds:
        // occupied by a player = effectively permanent; animals too strong for hero AND troops = animals change slowly;
        // skipped only because the hero is away = short (he is back soon).
        public enum SkipKind { NoLongerOasis, TooStrong, HeroAwayOverTroopLimit }

        public static DateTime SkipUntil(SkipKind kind, DateTime now) => kind switch
        {
            SkipKind.NoLongerOasis => now.AddHours(6),
            SkipKind.TooStrong => now.AddMinutes(60),
            _ => now.AddMinutes(10),
        };

        // 2026-12-15: a run that ended because no troop slot has enough troops at home and the hero is not available has
        // nothing to send for a while (the Park troops trip took slot 1 away for 12 h); the next look comes no earlier than this.
        public const int ExhaustedRunMinMinutes = 25;

        public static DateTime ExhaustedRun(DateTime now, DateTime scheduled, int jitterMinutes)
        {
            var earliest = now.AddMinutes(ExhaustedRunMinMinutes + Math.Clamp(jitterMinutes, 0, 10));
            return scheduled > earliest ? scheduled : earliest;
        }

        // 2026-12-15 (user decision: lazy paging): page 1 of the surrounding report is read as before; only when it yields fewer
        // than MinCandidates different oases within the distance, the next page is read - at most MaxExtraPages more. A normal
        // day costs no extra page load.
        public const int MinCandidates = 8;
        public const int MaxExtraPages = 2;

        // 2026-12-18 (user request): oases the user typed in Account Setting are candidates in addition to the
        // ones found in the surrounding reports. Same tile -> kept once (report entry wins, it has the same distance);
        // never-attack coordinates are dropped here so their tile is not even opened; typed oases are NOT cut by the
        // max distance (the user chose them on purpose); the result is nearest first like the report list.
        public static IReadOnlyList<(int X, int Y, double Distance)> MergeTyped(
            IReadOnlyList<(int X, int Y, double Distance)> fromReports,
            IEnumerable<(int X, int Y)> typed,
            int villageX,
            int villageY,
            Func<int, int, bool> isNeverAttack)
        {
            var result = fromReports.Where(c => !isNeverAttack(c.X, c.Y)).ToList();
            var known = result.Select(c => (c.X, c.Y)).ToHashSet();

            foreach (var (x, y) in typed)
            {
                if (isNeverAttack(x, y) || !known.Add((x, y))) continue;
                var dx = x - villageX;
                var dy = y - villageY;
                result.Add((x, y, Math.Sqrt((double)dx * dx + (double)dy * dy)));
            }

            return result.OrderBy(c => c.Distance).ToList();
        }

        public static bool NeedsMorePages(int candidates, int extraPagesRead, bool hasNextPage)
            => hasNextPage && candidates < MinCandidates && extraPagesRead < MaxExtraPages;

        public static DateTime ParkEmptyRun(DateTime now, DateTime scheduled, int jitterMinutes)
        {
            var jitter = Math.Clamp(jitterMinutes, 0, EmptyRunJitterMaxMinutes);
            var earliest = now.AddMinutes(EmptyRunMinMinutes + jitter);
            return scheduled > earliest ? scheduled : earliest;
        }
    }
}
