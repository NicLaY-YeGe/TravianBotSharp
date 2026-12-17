using MainCore.Enums;

namespace MainCore.Test.Parsers
{
    public class UpgradeParser : BaseParser
    {
        private const string CrannyEmpty = "Parsers/Upgrade/CrannyEmpty.html";
        private const string MarketplaceConstructed = "Parsers/Upgrade/MarketplaceConstructed.html";
        private const string MarketplaceWithoutResource = "Parsers/Upgrade/MarketplaceWithoutResource.html";
        private const string CroplandConstructed = "Parsers/Upgrade/CroplandConstructed.html";
        private const string CroplandEmpty = "Parsers/Upgrade/CroplandEmpty.html";

        [Theory]
        [InlineData(CrannyEmpty, BuildingEnums.Cranny)]
        [InlineData(MarketplaceConstructed, BuildingEnums.Marketplace)]
        [InlineData(MarketplaceWithoutResource, BuildingEnums.Marketplace)]
        [InlineData(CroplandConstructed, BuildingEnums.Cropland)]
        [InlineData(CroplandEmpty, BuildingEnums.Cropland)]
        public void GetRequiredResource(string path, BuildingEnums building)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.UpgradeParser.GetRequiredResource(_html, building);
            actual.Count.ShouldBe(5);
        }

        // 2026-12-12: real capture of the Academy page while every construction slot was busy (only the gold master-builder button).
        [Fact]
        public void IsQueueFullPage_AcademyWithOnlyMasterBuilderButton_IsTrue()
        {
            _html.Load("Parsers/Upgrade/AcademyQueueFull.html");
            MainCore.Parsers.UpgradeParser.IsQueueFullPage(_html).ShouldBeTrue();
            MainCore.Parsers.UpgradeParser.GetUpgradeButton(_html).ShouldBeNull();
        }

        [Theory]
        [InlineData(MarketplaceConstructed)]
        [InlineData(CroplandConstructed)]
        [InlineData(CroplandEmpty)]
        [InlineData(MarketplaceWithoutResource)] // same buttons as a full queue, but with the red "not enough resources" line
        public void IsQueueFullPage_PageWithItsNormalButtonOrAResourceShortage_IsFalse(string path)
        {
            _html.Load(path);
            MainCore.Parsers.UpgradeParser.IsQueueFullPage(_html).ShouldBeFalse();
        }

        [Fact]
        public void GetTimeWhenEnoughResource()
        {
            _html.Load(MarketplaceWithoutResource);
            var actual = MainCore.Parsers.UpgradeParser.GetTimeWhenEnoughResource(_html, BuildingEnums.Marketplace);
            actual.ShouldBeGreaterThan(TimeSpan.Zero);
        }

        [Theory]
        [InlineData(CrannyEmpty, BuildingEnums.Cranny)]
        [InlineData(CroplandEmpty, BuildingEnums.Cropland)]
        public void GetConstructButton(string path, BuildingEnums building)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.UpgradeParser.GetConstructButton(_html, building);
            actual.ShouldNotBeNull();
        }

        [Theory]
        [InlineData(MarketplaceConstructed)]
        [InlineData(CroplandConstructed)]
        public void GetUpgradeButton(string path)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.UpgradeParser.GetUpgradeButton(_html);
            actual.ShouldNotBeNull();
        }

        [Theory]
        [InlineData(MarketplaceConstructed)]
        [InlineData(CroplandConstructed)]
        public void GetSpecialUpgradeButton(string path)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.UpgradeParser.GetSpecialUpgradeButton(_html);
            actual.ShouldNotBeNull();
        }
    }
}