using System.Collections.Concurrent;

namespace MainCore.Commands.Features.CounterStrike
{
    // In-memory (like AttackReservationStore / DefendAttackMemory: after a restart the next Rally Point read
    // simply plans again). Two jobs:
    //  * our own travel time to an attacker's village never changes, so it is measured once (a probe
    //    navigates away from the attacked village) and remembered;
    //  * a strike that was already sent for an attack must not be planned again.
    public static class CounterStrikeMemory
    {
        private static readonly ConcurrentDictionary<(int AccountId, int VillageId, int X, int Y), double> TravelSeconds = new();
        private static readonly ConcurrentDictionary<(int AccountId, int X, int Y), DateTime> Fired = new();

        // Same attack within this tolerance (the countdown is re-read; reads differ by a few seconds).
        private const double SameAttackToleranceSeconds = 90;
        private static readonly TimeSpan Keep = TimeSpan.FromHours(6);

        public static void RememberTravel(int accountId, int fromVillageId, int x, int y, double seconds)
            => TravelSeconds[(accountId, fromVillageId, x, y)] = seconds;

        public static double? GetTravel(int accountId, int fromVillageId, int x, int y)
            => TravelSeconds.TryGetValue((accountId, fromVillageId, x, y), out var seconds) ? seconds : null;

        public static void MarkFired(int accountId, int x, int y, DateTime impactAt, DateTime now)
        {
            Prune(now);
            Fired[(accountId, x, y)] = impactAt;
        }

        // True when a strike was already sent for the attack that lands at impactAt (or an earlier one).
        public static bool WasFired(int accountId, int x, int y, DateTime impactAt)
            => Fired.TryGetValue((accountId, x, y), out var firedFor)
               && impactAt <= firedFor.AddSeconds(SameAttackToleranceSeconds);

        public static void Clear()
        {
            TravelSeconds.Clear();
            Fired.Clear();
        }

        private static void Prune(DateTime now)
        {
            foreach (var (key, impact) in Fired)
            {
                if (now - impact > Keep) Fired.TryRemove(key, out _);
            }
        }
    }
}
