using MainCore.Commands.Features.OasisScout;

namespace MainCore.Test.Commands.Features.OasisScout
{
    public class OasisScoutRulesTest
    {
        private static readonly DateTime Now = new(2026, 11, 25, 20, 0, 0);

        [Theory]
        [InlineData(324, 300, 186, 0)]   // below the minimum: nothing
        [InlineData(324, 150, 186, 186)] // between minimum and wanted: all that is home
        [InlineData(324, 150, 400, 324)] // enough: the wanted amount
        [InlineData(324, 0, 1, 1)]       // no minimum configured: at least 1 troop
        [InlineData(324, 0, 0, 0)]
        [InlineData(0, 0, 50, 0)]
        public void TroopsToSend_CapsAtWhatIsHome_ButNotBelowTheMinimum(long wanted, long floor, long available, long expected)
        {
            OasisScoutRules.TroopsToSend(wanted, floor, available).ShouldBe(expected);
        }

        [Fact]
        public void ParkEmptyRun_ShortConfiguredInterval_IsLifted()
        {
            OasisScoutRules.ParkEmptyRun(Now, Now.AddMinutes(12), 0).ShouldBe(Now.AddMinutes(30));
        }

        [Fact]
        public void ParkEmptyRun_AddsTheJitter_ButCapsIt()
        {
            OasisScoutRules.ParkEmptyRun(Now, Now.AddMinutes(12), 7).ShouldBe(Now.AddMinutes(37));
            OasisScoutRules.ParkEmptyRun(Now, Now.AddMinutes(12), 99).ShouldBe(Now.AddMinutes(40));
        }

        [Fact]
        public void ParkEmptyRun_LongerConfiguredInterval_Wins()
        {
            OasisScoutRules.ParkEmptyRun(Now, Now.AddMinutes(90), 5).ShouldBe(Now.AddMinutes(90));
        }
    }
}
