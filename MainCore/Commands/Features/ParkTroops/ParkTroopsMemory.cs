using System.Collections.Concurrent;

namespace MainCore.Commands.Features.ParkTroops
{
    // 2026-12-06: what ParkTroopsTask already did for the "away" moment it is planning for: the random lead picked for it,
    // how many sends failed, and whether it is finished (sent, nothing at home, village attacked, given up). Memory only:
    // after a restart the task plans again; troops that are out already show up as "nothing at home", so nothing is sent
    // twice. Pure (plain ints), keyed by the village's database id.
    public static class ParkTroopsMemory
    {
        public sealed record State(DateTime AwayAt, int LeadMinutes, int Attempts, bool Done);

        private static readonly ConcurrentDictionary<int, State> Items = new();

        public static State? Get(int villageId)
            => Items.TryGetValue(villageId, out var state) ? state : null;

        public static void Set(int villageId, State state) => Items[villageId] = state;

        public static void Clear(int villageId) => Items.TryRemove(villageId, out _);
    }
}
