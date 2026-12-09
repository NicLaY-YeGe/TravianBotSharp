using MainCore.Commands.Features.Scheduling;
using MainCore.Entities;

namespace MainCore.Test.Commands.Features.Scheduling
{
    public class MerchantBusyMemoryTest
    {
        private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0);

        [Fact]
        public void Block_HoldsUntilItExpires()
        {
            var village = new VillageId(920001);
            MerchantBusyMemory.IsBusy(village, Now).ShouldBeFalse();

            MerchantBusyMemory.Block(village, Now.AddMinutes(6));
            MerchantBusyMemory.IsBusy(village, Now.AddMinutes(5)).ShouldBeTrue();
            MerchantBusyMemory.IsBusy(village, Now.AddMinutes(6)).ShouldBeFalse();

            MerchantBusyMemory.Clear(village);
        }

        [Fact]
        public void Block_IsPerVillage()
        {
            var a = new VillageId(920011);
            var b = new VillageId(920012);
            MerchantBusyMemory.Block(a, Now.AddMinutes(6));
            MerchantBusyMemory.IsBusy(b, Now).ShouldBeFalse();
            MerchantBusyMemory.Clear(a);
        }

        [Fact]
        public void Seconds_StaysInRange()
        {
            var random = new Random(1);
            for (var i = 0; i < 200; i++)
            {
                var s = MerchantBusyMemory.Seconds(random);
                s.ShouldBeInRange(MerchantBusyMemory.MinSeconds, MerchantBusyMemory.MaxSeconds);
            }
        }
    }
}
