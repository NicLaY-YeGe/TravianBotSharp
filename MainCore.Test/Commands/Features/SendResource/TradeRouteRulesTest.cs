using MainCore.Commands.Features.SendResource;

namespace MainCore.Test.Commands.Features.SendResource
{
    public class TradeRouteRulesTest
    {
        [Theory]
        [InlineData(10000, 9000, 80, 0, 1000)]   // keep 8000, surplus 1000
        [InlineData(10000, 7000, 80, 0, 0)]      // below the line
        [InlineData(10000, 9000, 80, 8500, 500)] // build job keeps 8500
        [InlineData(0, 500, 80, 0, 0)]           // unknown capacity
        [InlineData(10000, 9999, 150, 0, 99)]    // percent clamped to 99 -> keep 9900
        public void Surplus_IsWhatSitsAboveTheKeepLine(long capacity, long stock, int percent, long floor, long expected)
        {
            TradeRouteRules.Surplus(capacity, stock, percent, floor).ShouldBe(expected);
        }

        [Fact]
        public void Plan_RoundsToWholeLoadsAndTakesTheBiggestSurplusFirst()
        {
            var plan = TradeRouteRules.Plan(
                new Dictionary<string, long> { ["wood"] = 2000, ["clay"] = 3100 },
                new Dictionary<string, long>(),
                freeMerchantsTotal: 100000, maxPerShipment: 0);

            plan["clay"].ShouldBe(3000);
            plan["wood"].ShouldBe(1500);
        }

        [Fact]
        public void Plan_RespectsTheShipmentCapAndTheFreeMerchants()
        {
            var surplus = new Dictionary<string, long> { ["wood"] = 9000, ["clay"] = 9000 };
            var capped = TradeRouteRules.Plan(surplus, new Dictionary<string, long>(), 100000, 2000);
            capped.Values.Sum().ShouldBe(1500);

            var merchants = TradeRouteRules.Plan(surplus, new Dictionary<string, long>(), 3000, 0);
            merchants.Values.Sum().ShouldBe(3000);
        }

        [Fact]
        public void Plan_RespectsTheReceiverRoom()
        {
            var plan = TradeRouteRules.Plan(
                new Dictionary<string, long> { ["wood"] = 5000 },
                new Dictionary<string, long> { ["wood"] = 1600 },
                100000, 0);
            plan["wood"].ShouldBe(1500);

            TradeRouteRules.Plan(
                new Dictionary<string, long> { ["wood"] = 5000 },
                new Dictionary<string, long> { ["wood"] = 0 },
                100000, 0).ShouldBeEmpty();
        }
    }
}
