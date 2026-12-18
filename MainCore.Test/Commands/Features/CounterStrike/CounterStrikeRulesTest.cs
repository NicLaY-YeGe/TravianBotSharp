using MainCore.Commands.Features.CounterStrike;
using MainCore.Enums;
using MainCore.Parsers;

namespace MainCore.Test.Commands.Features.CounterStrike
{
    public class CounterStrikeRulesTest
    {
        private static readonly DateTime Impact = new(2026, 12, 18, 12, 0, 0);

        [Fact]
        public void Distance_IsPythagorean()
        {
            CounterStrikeRules.Distance(0, 0, 3, 4, null).ShouldBe(5.0);
        }

        [Fact]
        public void Distance_WrapsAroundTheMapEdge()
        {
            // radius 200 -> width 401: x=-199 and x=199 are 3 apart across the edge, not 398.
            CounterStrikeRules.Distance(-199, 0, 199, 0, 200).ShouldBe(3.0);
            CounterStrikeRules.Distance(-199, 0, 199, 0, null).ShouldBe(398.0);
        }

        [Fact]
        public void TravelSeconds_FollowsTheGameFormula()
        {
            // 30 fields, catapult 3 f/h, speed x1 = 10 h
            CounterStrikeRules.TravelSeconds(30, 3, 1).ShouldBe(36000.0);
            // speed x5 -> 2 h
            CounterStrikeRules.TravelSeconds(30, 3, 5).ShouldBe(7200.0);
        }

        [Fact]
        public void DeriveServerSpeed_SnapsToARealServerSpeed()
        {
            // 24 fields, our army 6 f/h at x5 -> 0.8 h = 2880 s; measured 2879 (rounding) still gives 5
            CounterStrikeRules.DeriveServerSpeed(24, 6, 2879).ShouldBe(5.0);
            CounterStrikeRules.DeriveServerSpeed(24, 6, 2880).ShouldBe(5.0);
        }

        [Fact]
        public void DeriveServerSpeed_BadInput_IsNull()
        {
            CounterStrikeRules.DeriveServerSpeed(0, 6, 100).ShouldBe(null);
            CounterStrikeRules.DeriveServerSpeed(10, 0, 100).ShouldBe(null);
            CounterStrikeRules.DeriveServerSpeed(10, 6, 0).ShouldBe(null);
        }

        [Fact]
        public void Compute_AimsAtTheMiddleOfTheAllowedWindow()
        {
            // enemy village 30 fields away, catapult at x5 -> 7200 s way home; we need 1000 s to get there
            var plan = CounterStrikeRules.Compute(Impact, 30, 3, 5, 1000, maxLateSeconds: 3);

            plan.EnemyTravelSeconds.ShouldBe(7200.0);
            plan.ReturnAt.ShouldBe(Impact.AddSeconds(7200));
            plan.ArrivalAt.ShouldBe(Impact.AddSeconds(7200 + 1.5));
            plan.ConfirmAt.ShouldBe(Impact.AddSeconds(7200 + 1.5 - 1000));
        }

        [Fact]
        public void IsTooLate_OnlyAfterHalfTheWindow()
        {
            var plan = CounterStrikeRules.Compute(Impact, 30, 3, 5, 1000, 3);

            CounterStrikeRules.IsTooLate(plan, plan.ConfirmAt, 3).ShouldBeFalse();
            CounterStrikeRules.IsTooLate(plan, plan.ConfirmAt.AddSeconds(1.5), 3).ShouldBeFalse();
            CounterStrikeRules.IsTooLate(plan, plan.ConfirmAt.AddSeconds(1.6), 3).ShouldBeTrue();
        }

        [Fact]
        public void IsFeasible_NeedsPrepTime()
        {
            var plan = CounterStrikeRules.Compute(Impact, 30, 3, 5, 1000, 3);
            var now = plan.ConfirmAt.AddSeconds(-90);

            CounterStrikeRules.IsFeasible(plan, now, 60).ShouldBeTrue();
            CounterStrikeRules.IsFeasible(plan, now.AddSeconds(40), 60).ShouldBeFalse();
        }

        [Fact]
        public void BaseSpeed_KnownTroopsAndSlowest()
        {
            CounterStrikeRules.BaseSpeed(TroopEnums.TeutonCatapult).ShouldBe(3.0);
            CounterStrikeRules.BaseSpeed(TroopEnums.Hero).ShouldBe(null);
            CounterStrikeRules.SlowestSpeed([TroopEnums.Axeman, TroopEnums.Paladin]).ShouldBe(6.0);
            CounterStrikeRules.SlowestSpeed([TroopEnums.Axeman, TroopEnums.Hero]).ShouldBe(null);
        }

        [Fact]
        public void SelectTargets_OnlyAttacksWithOrigin_LatestWavePerVillage()
        {
            var movements = new List<RallyPointOverviewParser.IncomingMovement>
            {
                new(RallyPointOverviewParser.IncomingKind.Attack, 600, "a", 10, 20, 111),
                new(RallyPointOverviewParser.IncomingKind.Attack, 900, "b", 10, 20, 111),
                new(RallyPointOverviewParser.IncomingKind.Raid, 100, "c", 5, 5, 222),
                new(RallyPointOverviewParser.IncomingKind.Attack, 300, "d"),
                new(RallyPointOverviewParser.IncomingKind.Attack, 400, "e", -3, 4, 333),
            };

            var targets = CounterStrikeRules.SelectTargets(movements);

            targets.Count.ShouldBe(2);
            targets[0].X.ShouldBe(-3);
            targets[0].Seconds.ShouldBe(400);
            targets[1].X.ShouldBe(10);
            targets[1].Seconds.ShouldBe(900);
        }
    }
}
