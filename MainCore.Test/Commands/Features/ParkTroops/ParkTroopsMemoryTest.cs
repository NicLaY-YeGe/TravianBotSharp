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
            ParkTroopsMemory.Set(village, new ParkTroopsMemory.State(away, 14, 0, false));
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
    }
}
