using MainCore.Enums;
using MainCore.Parsers;

namespace MainCore.Commands.Features.CounterStrike
{
    // 2026-12-18 (user request, "dönüşte gafil avlama"): a player attacks us with catapults, which are
    // slow (3 fields/h). His army walks home at that speed, so we know to the second when it is back in
    // his village: ReturnAt = impact + distance / (3 * serverSpeed). We then send our own (catapult-less,
    // faster) troops from one fixed village so they land in HIS village right after that moment and cut
    // down the army that has just walked in.
    //
    // Pure maths only (no browser, no database) so it is unit tested.
    //
    //   P = our own travel time to his village (measured by the game: the confirmation screen / probe)
    //   D = his army's way back = distance(his village, our attacked village) / (3 * serverSpeed)
    //   StrikeAt (the confirm click) = impact + D + aim - P,  aim = MaxLate / 2
    //
    // "At most 3 seconds late" (user): arriving at ReturnAt + aim means a click that is up to MaxLate/2
    // late or early still lands inside [ReturnAt, ReturnAt + MaxLate]; the task never clicks early, so
    // only the late side is a real risk, and a click later than ConfirmAt + aim is aborted.
    // Tournament Square is ignored on purpose (user decision) - it only shortens long ways for BOTH sides.
    public sealed record CounterStrikePlan(
        DateTime ImpactAt,
        DateTime ReturnAt,
        DateTime ArrivalAt,
        DateTime ConfirmAt,
        double EnemyDistance,
        double EnemyTravelSeconds,
        double MyTravelSeconds,
        double ServerSpeed);

    public sealed record CounterStrikeTarget(int X, int Y, int? TileId, int Seconds);

    public static class CounterStrikeRules
    {
        // Catapult / ram base speed in fields per hour (Travian Legends, all tribes).
        public const double DefaultEnemySpeed = 3;

        public const int DefaultMaxLateSeconds = 3;

        // Server speeds that really exist; the derived value is snapped to the nearest within SnapTolerance.
        private static readonly double[] KnownServerSpeeds = [1, 2, 3, 5, 10, 20, 25, 30, 40, 50, 100, 200, 250, 500, 1000];
        private const double SnapTolerance = 0.06;

        // Fields per hour at server speed x1, no Tournament Square, no hero item. Taken from the game's
        // unit table from memory - if one is wrong the typed server speed (setting) overrides the derived one.
        public static double? BaseSpeed(TroopEnums troop) => troop switch
        {
            TroopEnums.Legionnaire => 6,
            TroopEnums.Praetorian => 5,
            TroopEnums.Imperian => 7,
            TroopEnums.EquitesLegati => 16,
            TroopEnums.EquitesImperatoris => 14,
            TroopEnums.EquitesCaesaris => 10,
            TroopEnums.RomanRam => 4,
            TroopEnums.RomanCatapult => 3,
            TroopEnums.RomanChief => 4,
            TroopEnums.RomanSettler => 5,

            TroopEnums.Clubswinger => 7,
            TroopEnums.Spearman => 7,
            TroopEnums.Axeman => 6,
            TroopEnums.Scout => 9,
            TroopEnums.Paladin => 10,
            TroopEnums.TeutonicKnight => 9,
            TroopEnums.TeutonRam => 4,
            TroopEnums.TeutonCatapult => 3,
            TroopEnums.TeutonChief => 4,
            TroopEnums.TeutonSettler => 5,

            TroopEnums.Phalanx => 7,
            TroopEnums.Swordsman => 6,
            TroopEnums.Pathfinder => 17,
            TroopEnums.TheutatesThunder => 19,
            TroopEnums.Druidrider => 16,
            TroopEnums.Haeduan => 13,
            TroopEnums.GaulRam => 4,
            TroopEnums.GaulCatapult => 3,
            TroopEnums.GaulChief => 5,
            TroopEnums.GaulSettler => 5,

            TroopEnums.SlaveMilitia => 7,
            TroopEnums.AshWarden => 7,
            TroopEnums.KhopeshWarrior => 7,
            TroopEnums.SopduExplorer => 16,
            TroopEnums.AnhurGuard => 15,
            TroopEnums.ReshephChariot => 10,
            TroopEnums.EgyptianRam => 4,
            TroopEnums.EgyptianCatapult => 3,
            TroopEnums.EgyptianChief => 4,
            TroopEnums.EgyptianSettler => 5,

            TroopEnums.Mercenary => 7,
            TroopEnums.Bowman => 6,
            TroopEnums.Spotter => 19,
            TroopEnums.SteppeRider => 16,
            TroopEnums.Marksman => 15,
            TroopEnums.Marauder => 14,
            TroopEnums.HunRam => 4,
            TroopEnums.HunCatapult => 3,
            TroopEnums.HunChief => 5,
            TroopEnums.HunSettler => 5,
            _ => null,
        };

        // The army moves at the speed of its slowest unit. Null when nothing is known.
        public static double? SlowestSpeed(IEnumerable<TroopEnums> troops)
        {
            double? slowest = null;
            foreach (var troop in troops)
            {
                var speed = BaseSpeed(troop);
                if (speed is null) return null;
                if (slowest is null || speed < slowest) slowest = speed;
            }
            return slowest;
        }

        // Map distance with wrap-around (the map is a torus of width 2R+1). Radius unknown = plain distance.
        public static double Distance(int x1, int y1, int x2, int y2, int? radius)
        {
            double dx = Math.Abs(x1 - x2);
            double dy = Math.Abs(y1 - y2);
            if (radius is > 0)
            {
                var width = 2 * radius.Value + 1;
                dx = Math.Min(dx, width - dx);
                dy = Math.Min(dy, width - dy);
            }
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public static double TravelSeconds(double distance, double speedFieldsPerHour, double serverSpeed)
            => distance * 3600.0 / (speedFieldsPerHour * serverSpeed);

        // Server speed from one measured trip of OUR OWN army: S = distance / (speed * hours). Snapped to a
        // real server speed when within 6 %, otherwise the raw value (still exact enough: the same S is used
        // for the enemy's way back, so a wrong snap target is the only real risk).
        public static double? DeriveServerSpeed(double myDistance, double myArmySpeed, double myTravelSeconds)
        {
            if (myDistance <= 0 || myArmySpeed <= 0 || myTravelSeconds <= 0) return null;

            var raw = myDistance * 3600.0 / (myArmySpeed * myTravelSeconds);
            foreach (var known in KnownServerSpeeds)
            {
                if (Math.Abs(raw - known) / known <= SnapTolerance) return known;
            }
            return raw;
        }

        public static CounterStrikePlan Compute(
            DateTime impactAt,
            double enemyDistance,
            double enemySpeed,
            double serverSpeed,
            double myTravelSeconds,
            int maxLateSeconds)
        {
            var enemyTravel = Math.Round(TravelSeconds(enemyDistance, enemySpeed, serverSpeed));
            var returnAt = impactAt.AddSeconds(enemyTravel);
            var aim = Math.Max(0, maxLateSeconds) / 2.0;
            var arrivalAt = returnAt.AddSeconds(aim);
            var confirmAt = arrivalAt.AddSeconds(-myTravelSeconds);
            return new CounterStrikePlan(impactAt, returnAt, arrivalAt, confirmAt, enemyDistance, enemyTravel, myTravelSeconds, serverSpeed);
        }

        // Enough time left to open the send page and fill the form before the click.
        public static bool IsFeasible(CounterStrikePlan plan, DateTime now, int minPrepSeconds)
            => (plan.ConfirmAt - now).TotalSeconds >= minPrepSeconds;

        // Too late to still arrive inside [ReturnAt, ReturnAt + maxLate]: clicking now would land after that.
        public static bool IsTooLate(CounterStrikePlan plan, DateTime now, int maxLateSeconds)
            => now > plan.ConfirmAt.AddSeconds(Math.Max(0, maxLateSeconds) / 2.0);

        // One target per attacker village: only ATTACKS (raids carry no catapults), with a readable origin,
        // and of several waves from the same village the LATEST one (his army is only home after the last
        // wave has landed and walked back).
        public static List<CounterStrikeTarget> SelectTargets(IEnumerable<RallyPointOverviewParser.IncomingMovement> movements)
        {
            return movements
                .Where(m => m.Kind == RallyPointOverviewParser.IncomingKind.Attack && m.OriginX is not null && m.OriginY is not null)
                .GroupBy(m => (m.OriginX!.Value, m.OriginY!.Value))
                .Select(g => g.OrderByDescending(m => m.Seconds).First())
                .Select(m => new CounterStrikeTarget(m.OriginX!.Value, m.OriginY!.Value, m.OriginTileId, m.Seconds))
                .OrderBy(t => t.Seconds)
                .ToList();
        }
    }
}
