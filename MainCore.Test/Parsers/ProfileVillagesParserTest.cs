using MainCore.Parsers;

namespace MainCore.Test.Parsers
{
    public class ProfileVillagesParserTest
    {
        // Cut from the real /profile capture of 2026-12-09 (village 22459 = T-5X-1001, 33411 = capital).
        private const string Page =
            "<script>window.Travian.React.PlayerProfile.render({\"viewData\":{\"data\":{\"player\":{\"id\":1314,\"name\":\"YeGe\"," +
            "\"ranks\":{\"populationRank\":346,\"population\":7711},\"villages\":[" +
            "{\"id\":22459,\"name\":\"T-5X-1001\",\"tribeId\":3,\"mapId\":66724,\"population\":991,\"victoryPoints\":null,\"x\":-43,\"y\":34}," +
            "{\"id\":33411,\"name\":\"T-5X-1002\",\"tribeId\":3,\"mapId\":65918,\"population\":769,\"victoryPoints\":null,\"x\":-47,\"y\":36}," +
            "{\"id\":51323,\"name\":\"A \\\"quoted\\\" name\",\"tribeId\":3,\"mapId\":65521,\"population\":266,\"victoryPoints\":null,\"x\":-43,\"y\":37}]," +
            "\"profile\":{}},\"ownPlayer\":{\"villages\":[{\"id\":22459,\"sortIndex\":1},{\"id\":33411,\"sortIndex\":2}]}}}});</script>";

        [Fact]
        public void GetPopulations_ReadsEveryVillageById()
        {
            var result = ProfileVillagesParser.GetPopulations(Page);
            result.Count.ShouldBe(3);
            result[22459].ShouldBe(991);
            result[33411].ShouldBe(769);
            result[51323].ShouldBe(266);
        }

        [Fact]
        public void GetPopulations_IgnoresTheSortIndexList()
            => ProfileVillagesParser.GetPopulations("{\"villages\":[{\"id\":22459,\"sortIndex\":1}]}").ShouldBeEmpty();

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("<html>no data</html>")]
        public void GetPopulations_NoData_ReturnsEmpty(string? html)
            => ProfileVillagesParser.GetPopulations(html).ShouldBeEmpty();
    }
}
