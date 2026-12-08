using HtmlAgilityPack;

namespace MainCore.Test.Parsers
{
    public class AdventureParser : BaseParser
    {
        private const string AdventuresPage = "Parsers/Adventures/AdventuresPage.html";
        private const string AdventuresPageEmpty = "Parsers/Adventures/AdventuresPageEmpty.html";
        private const string AdventuresPageOnItsWay = "Parsers/Adventures/AdventuresPageOnItsWay.html";
        private const string ResourceFieldsPage = "Parsers/Adventures/ResourceFieldsPage.html";

        [Theory]
        [InlineData(AdventuresPage, true)]
        [InlineData(ResourceFieldsPage, false)]
        public void IsAdventurePage(string path, bool expected)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.AdventureParser.IsAdventurePage(_html);
            actual.ShouldBe(expected);
        }

        [Fact]
        public void GetHeroAdventureButton()
        {
            _html.Load(AdventuresPage);
            var actual = MainCore.Parsers.AdventureParser.GetHeroAdventureButton(_html);
            actual.ShouldNotBeNull();
        }

        [Theory]
        [InlineData(AdventuresPage, true)]
        [InlineData(AdventuresPageEmpty, false)]
        public void CanStartAdventure(string path, bool expected)
        {
            _html.Load(path);
            var actual = MainCore.Parsers.AdventureParser.CanStartAdventure(_html);
            actual.ShouldBe(expected);
        }

        [Fact]
        public void GetAdventureDuration()
        {
            _html.Load(AdventuresPageOnItsWay);
            var actual = MainCore.Parsers.AdventureParser.GetAdventureDuration(_html);
            actual.ShouldBeGreaterThan(TimeSpan.Zero);
        }

        [Fact]
        public void GetAdventureButton()
        {
            _html.Load(AdventuresPage);
            var actual = MainCore.Parsers.AdventureParser.GetAdventureButton(_html);
            actual.ShouldNotBeNull();
        }

        [Fact]
        public void GetContinueButton()
        {
            _html.Load(AdventuresPageOnItsWay);
            var actual = MainCore.Parsers.AdventureParser.GetContinueButton(_html);
            actual.ShouldNotBeNull();
        }

        [Fact]
        public void IsExploreDisabled_NormalPage_False()
        {
            _html.Load(AdventuresPage);
            var button = MainCore.Parsers.AdventureParser.GetAdventureButton(_html);
            button.ShouldNotBeNull();
            MainCore.Parsers.AdventureParser.IsExploreDisabled(button).ShouldBeFalse();
        }

        [Fact]
        public void IsExploreDisabled_GreyedOutByClass_True()
        {
            // 2026-11-04: the game greys the button out with a CSS class only (no disabled attribute).
            var doc = new HtmlDocument();
            doc.LoadHtml("<table id=\"heroAdventure\"><tbody><tr><td><button class=\"textButtonV2 disabled\">Explore</button></td></tr></tbody></table>");
            var button = MainCore.Parsers.AdventureParser.GetAdventureButton(doc);
            button.ShouldNotBeNull();
            MainCore.Parsers.AdventureParser.IsExploreDisabled(button).ShouldBeTrue();
        }

        [Fact]
        public void IsExploreDisabled_DisabledAttribute_True()
        {
            var doc = new HtmlDocument();
            doc.LoadHtml("<table id=\"heroAdventure\"><tbody><tr><td><button disabled>Explore</button></td></tr></tbody></table>");
            var button = MainCore.Parsers.AdventureParser.GetAdventureButton(doc);
            button.ShouldNotBeNull();
            MainCore.Parsers.AdventureParser.IsExploreDisabled(button).ShouldBeTrue();
        }

        [Fact]
        public void GetBlockedMessage_FindsTheRallyPointText()
        {
            var doc = new HtmlDocument();
            doc.LoadHtml("<div><div class=\"x\">The hero's home village needs a rally point in order to send the hero</div></div>");
            MainCore.Parsers.AdventureParser.GetBlockedMessage(doc).ShouldNotBeNull().ShouldContain("rally point");
        }

        [Fact]
        public void GetBlockedMessage_NormalPage_Null()
        {
            _html.Load(AdventuresPage);
            MainCore.Parsers.AdventureParser.GetBlockedMessage(_html).ShouldBeNull();
        }

        [Fact]
        public void GetAdventureInfo()
        {
            _html.Load(AdventuresPage);
            var adventureButton = MainCore.Parsers.AdventureParser.GetAdventureButton(_html);
            adventureButton.ShouldNotBeNull();
            var actual = MainCore.Parsers.AdventureParser.GetAdventureInfo(adventureButton);
            actual.ShouldNotContain("unknown");
            actual.ShouldNotContain("[~|~]");
        }

        // 2026-12-08: real capture of the adventure page while the hero is on its way back (ts50, React markup).
        private const string AdventuresPageHeroReturning = "Parsers/Adventures/AdventuresPageHeroReturning.html";

        [Fact]
        public void HeroReturning_IsAdventurePage()
        {
            _html.Load(AdventuresPageHeroReturning);
            MainCore.Parsers.AdventureParser.IsAdventurePage(_html).ShouldBeTrue();
        }

        [Fact]
        public void HeroReturning_TimerIsReadFromTimerReact()
        {
            _html.Load(AdventuresPageHeroReturning);
            MainCore.Parsers.AdventureParser.GetAdventureDuration(_html).ShouldBe(TimeSpan.FromSeconds(361));
        }

        [Fact]
        public void HeroReturning_ArrivalInIsReadFromTheGameData()
        {
            _html.Load(AdventuresPageHeroReturning);
            MainCore.Parsers.AdventureParser.GetArrivalInSeconds(_html).ShouldBe(385);
        }

        [Fact]
        public void HeroReturning_ExploreIsDisabledAndTheReasonIsTheHeroState()
        {
            _html.Load(AdventuresPageHeroReturning);
            var button = MainCore.Parsers.AdventureParser.GetAdventureButton(_html);
            button.ShouldNotBeNull();
            MainCore.Parsers.AdventureParser.IsExploreDisabled(button).ShouldBeTrue();
            MainCore.Parsers.AdventureParser.GetBlockedMessage(_html).ShouldNotBeNull().ShouldContain("on its way back");
        }

        [Fact]
        public void HeroReturning_InfoNamesDifficultyAndDistanceWithoutDirectionMarks()
        {
            _html.Load(AdventuresPageHeroReturning);
            var button = MainCore.Parsers.AdventureParser.GetAdventureButton(_html);
            button.ShouldNotBeNull();
            MainCore.Parsers.AdventureParser.GetAdventureInfo(button).ShouldBe("normal - 10 fields (Natarian village)");
        }

        [Theory]
        [InlineData("00:06:01", 361)]
        [InlineData("1:02:03", 3723)]
        [InlineData("21:26", 1286)]
        [InlineData("\u202D00:00:05\u202C", 5)]
        public void TryParseClock_Parses(string text, int seconds)
        {
            MainCore.Parsers.AdventureParser.TryParseClock(text, out var value).ShouldBeTrue();
            value.ShouldBe(TimeSpan.FromSeconds(seconds));
        }

        [Theory]
        [InlineData("")]
        [InlineData("soon")]
        [InlineData("00:00:00")]
        [InlineData("1:2:3:4")]
        public void TryParseClock_RejectsGarbageAndZero(string text)
        {
            MainCore.Parsers.AdventureParser.TryParseClock(text, out _).ShouldBeFalse();
        }

        // 2026-12-08: real capture of the page right AFTER pressing Explore (the user's fragment, wrapped in the page's own
        // #heroAdventure container as in the other fixtures).
        private const string AdventuresPageStarted = "Parsers/Adventures/AdventuresPageStarted.html";

        [Fact]
        public void Started_TimerIsTheOneWayArrival()
        {
            _html.Load(AdventuresPageStarted);
            MainCore.Parsers.AdventureParser.GetAdventureDuration(_html).ShouldBe(TimeSpan.FromSeconds(21 * 60 + 6));
        }

        [Fact]
        public void Started_ContinueButtonIsFound()
        {
            _html.Load(AdventuresPageStarted);
            MainCore.Parsers.AdventureParser.GetContinueButton(_html).ShouldNotBeNull();
        }
    }
}
