using System.Collections.Concurrent;

namespace MainCore.Commands.Features.OasisScout
{
    // 2026-12-15: oases this village's Oasis scout already found not sendable, with the time until which they are not opened
    // again (see OasisScoutRules.SkipUntil). Memory only: after a restart the first run looks at them once more.
    public static class OasisScoutMemory
    {
        private static readonly ConcurrentDictionary<(int Village, int X, int Y), DateTime> Items = new();

        public static void Remember(int villageId, int x, int y, OasisScoutRules.SkipKind kind, DateTime now)
        {
            var until = OasisScoutRules.SkipUntil(kind, now);
            Items.AddOrUpdate((villageId, x, y), until, (_, old) => old > until ? old : until);
        }

        public static bool IsSkipped(int villageId, int x, int y, DateTime now)
        {
            if (!Items.TryGetValue((villageId, x, y), out var until)) return false;
            if (until > now) return true;
            Items.TryRemove((villageId, x, y), out _);
            return false;
        }

        public static void Clear(int villageId)
        {
            foreach (var key in Items.Keys.Where(k => k.Village == villageId)) Items.TryRemove(key, out _);
        }
    }
}
