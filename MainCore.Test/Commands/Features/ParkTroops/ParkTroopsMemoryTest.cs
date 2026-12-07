using MainCore.Commands.Features.ParkTroops;

namespace MainCore.Test.Commands.Features.ParkTroops
{
    public class ParkTroopsMemoryTest
    {
        [Fact]
        public void SetGetClear_RoundTrips()
        {
            const int village = 987001;
            ParkTroopsMemory.Clear(village);
            ParkTroopsMemory.Get(village).ShouldBeNull();

            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            ParkTroopsMemory.Set(village, new ParkTroopsMemory.State(away, 14, 35, 0, false));
            var state = ParkTroopsMemory.Get(village);
            state.ShouldNotBeNull();
            state!.LeadMinutes.ShouldBe(14);
            state.Done.ShouldBeFalse();

            ParkTroopsMemory.Set(village, state with { Done = true, Attempts = 2 });
            ParkTroopsMemory.Get(village)!.Done.ShouldBeTrue();
            ParkTroopsMemory.Get(village)!.Attempts.ShouldBe(2);

            ParkTroopsMemory.Clear(village);
            ParkTroopsMemory.Get(village).ShouldBeNull();
        }

        [Fact]
        public void OasisHoldUntil_FollowsTheStoredState()
        {
            const int village = 987002;
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            ParkTroopsMemory.OasisHoldUntil(village, away.AddHours(-1)).ShouldBeNull();
            ParkTroopsMemory.Set(village, new ParkTroopsMemory.State(away, 15, 40, 0, false));
            ParkTroopsMemory.OasisHoldUntil(village, away.AddMinutes(-30)).ShouldBe(away.AddMinutes(1));
            ParkTroopsMemory.OasisHoldUntil(village, away.AddMinutes(-90)).ShouldBeNull();
            ParkTroopsMemory.Clear(village);
        }
    }
}
