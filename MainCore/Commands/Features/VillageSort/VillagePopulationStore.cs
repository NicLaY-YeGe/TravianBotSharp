using System.Collections.Concurrent;

namespace MainCore.Commands.Features.VillageSort
{
    // 2026-12-10: population of every village, last read from the profile page (ReadVillagePopulationTask, or the first step of
    // "Read from game" on the Overview tab). Memory only, like VillageOverviewStore: no database column, no schema patch. After
    // a restart the numbers are unknown until the next read ("Sort: population" asks for one when it needs it). Keyed by the
    // village id, so one store serves every account.
    public static class VillagePopulationStore
    {
        // Population changes slowly; a read older than this is repeated when the user picks the population sort again.
        public const int StaleAfterHours = 3;

        private static readonly ConcurrentDictionary<int, int> Items = new();
        private static long _lastReadTicks;

        public static void Set(IReadOnlyDictionary<int, int> populations, DateTime now)
        {
            foreach (var (villageId, population) in populations) Items[villageId] = population;
            Interlocked.Exchange(ref _lastReadTicks, now.Ticks);
        }

        // Population of the village, or 0 when it has not been read (sorts last, shows as unknown).
        public static int Get(int villageId) => Items.TryGetValue(villageId, out var population) ? population : 0;

        public static bool Has(int villageId) => Items.ContainsKey(villageId);

        public static bool NeedsRead(DateTime now)
        {
            var ticks = Interlocked.Read(ref _lastReadTicks);
            return ticks == 0 || now - new DateTime(ticks) > TimeSpan.FromHours(StaleAfterHours);
        }

        public static void Clear()
        {
            Items.Clear();
            Interlocked.Exchange(ref _lastReadTicks, 0);
        }
    }
}
