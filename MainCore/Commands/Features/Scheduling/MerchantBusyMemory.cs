using System.Collections.Concurrent;

namespace MainCore.Commands.Features.Scheduling
{
    // 2026-12-01 (live log 2026-12-01 00:02-10:16): Overflow to hammer and Balance both answered "No free merchants in V"
    // 27 times, in bursts - 00:57:43..00:58:42 alone had six Marketplace visits 7-14 s apart for village 47823. Both tasks end
    // Ok with ExecuteAt unchanged (the queue drops them), and the next storage update queues them again because `CanStart`
    // only looks at stock. Each visit costs 5-8 s of the single queue. When a village has just reported "no free merchants",
    // neither task is queued for it for a few minutes. Memory only (a restart asks again, the old behaviour). Pure.
    public static class MerchantBusyMemory
    {
        public const int MinSeconds = 5 * 60;
        public const int MaxSeconds = 8 * 60;

        private static readonly ConcurrentDictionary<int, DateTime> Until = new();

        public static int Seconds(Random random) => random.Next(MinSeconds, MaxSeconds + 1);

        public static void Block(VillageId villageId, DateTime until) => Until[villageId.Value] = until;

        public static bool IsBusy(VillageId villageId, DateTime now)
            => Until.TryGetValue(villageId.Value, out var until) && until > now;

        public static void Clear(VillageId villageId) => Until.TryRemove(villageId.Value, out _);
    }
}
