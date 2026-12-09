namespace MainCore.Parsers
{
    public static class AdventureParser
    {
        public static TimeSpan GetAdventureDuration(HtmlDocument doc)
        {
            var heroAdventure = doc.GetElementbyId("heroAdventure");
            if (heroAdventure is null) return TimeSpan.Zero;

            // Old markup: <span class="timer" value="SECONDS">.
            var timer = heroAdventure
                .Descendants("span")
                .FirstOrDefault(x => x.HasClass("timer"));
            if (timer is not null)
            {
                var seconds = timer.GetAttributeValue("value", 0);
                if (seconds > 0) return TimeSpan.FromSeconds(seconds);
            }

            // 2026-12-08 (capture of the new adventure page, ts50): the hero state is drawn by React:
            // <div class="heroState">... Arrival in <span class="timerReact">00:06:01</span> at 08:34</div>. There is no "timer" span
            // with a value attribute any more, which is why every start logged "could not read the adventure timer".
            var timerReact = heroAdventure
                .Descendants("span")
                .FirstOrDefault(x => x.HasClass("timerReact"));
            if (timerReact is not null && TryParseClock(timerReact.InnerText, out var clock)) return clock;

            // Same page: the game's own data, `"arrivalIn":385` (seconds) inside the GQL view data of the page script.
            var arrivalIn = GetArrivalInSeconds(doc);
            return arrivalIn > 0 ? TimeSpan.FromSeconds(arrivalIn) : TimeSpan.Zero;
        }

        // "00:06:01" / "1:02:03" / "12:05" (mm:ss). Pure, unit tested.
        public static bool TryParseClock(string? text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = CleanMarks(System.Net.WebUtility.HtmlDecode(text)).Split(':');
            if (parts.Length is < 2 or > 3) return false;
            var numbers = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i].Trim(), out numbers[i]) || numbers[i] < 0) return false;
            }
            value = parts.Length == 3
                ? new TimeSpan(numbers[0], numbers[1], numbers[2])
                : new TimeSpan(0, numbers[0], numbers[1]);
            return value > TimeSpan.Zero;
        }

        // `"status":{...,"arrivalAt":1796718851,"arrivalIn":385,...}` in the page script; the first "arrivalIn" is the hero's.
        public static int GetArrivalInSeconds(HtmlDocument doc)
        {
            var match = System.Text.RegularExpressions.Regex.Match(doc.DocumentNode.InnerHtml, "\"arrivalIn\"\\s*:\\s*(\\d+)");
            return match.Success && int.TryParse(match.Groups[1].Value, out var seconds) ? seconds : 0;
        }

        public static bool IsAdventurePage(HtmlDocument doc)
        {
            var table = doc.DocumentNode
                .Descendants("table")
                .Any(x => x.HasClass("adventureList"));
            return table;
        }

        public static HtmlNode? GetHeroAdventureButton(HtmlDocument doc)
        {
            var adventureButton = doc.DocumentNode
                .Descendants("a")
                .FirstOrDefault(x => x.HasClass("adventure") && x.HasClass("round"));
            return adventureButton;
        }

        public static bool CanStartAdventure(HtmlDocument doc)
        {
            var heroStatus = doc.DocumentNode
                .Descendants("div")
                .FirstOrDefault(x => x.HasClass("heroStatus"));
            if (heroStatus is null) return false;
            var heroHome = heroStatus.Descendants("i")
                .Any(x => x.HasClass("heroHome"));
            if (!heroHome) return false;

            var adventureButton = GetHeroAdventureButton(doc);
            if (adventureButton is null) return false;

            var adventureAvailabe = adventureButton.Descendants("div")
                .Any(x => x.HasClass("content"));
            return adventureAvailabe;
        }

        public static HtmlNode? GetAdventureButton(HtmlDocument doc)
        {
            var adventureTable = doc.GetElementbyId("heroAdventure");
            if (adventureTable is null) return null;

            var adventureTableBody = adventureTable
                .Descendants("tbody")
                .FirstOrDefault();
            if (adventureTableBody is null) return null;

            var adventureTableBodyRow = adventureTableBody
                .Descendants("tr")
                .FirstOrDefault();
            if (adventureTableBodyRow is null) return null;

            var startAdventureButton = adventureTableBodyRow
                .Descendants("button")
                .FirstOrDefault();
            return startAdventureButton;
        }

        // 2026-11-04 (live log 10:03-10:18 + the user's screenshot): the hero's home village lost its Rally Point,
        // the game showed "The hero's home village needs a rally point in order to send the hero" and greyed the
        // Explore button out. A greyed button is only a CSS class (CLAUDE.md rule 11), so the click "worked" and the bot
        // waited 180 s for the Continue button, four times, until the account was paused.
        public static bool IsExploreDisabled(HtmlNode button)
        {
            return button.Attributes.Contains("disabled") || button.HasClass("disabled");
        }

        // Best-effort text of the game's red warning on the adventure dialog (log/diagnostics only - never used to
        // decide anything). Looks for an element whose class says error/warning, then for the known rally point text.
        public static string? GetBlockedMessage(HtmlDocument doc)
        {
            var flagged = doc.DocumentNode
                .Descendants()
                .Where(x => x.NodeType == HtmlNodeType.Element)
                .Where(x => ClassContains(x, "error") || ClassContains(x, "warning"))
                .Select(x => CleanText(x.InnerText))
                .FirstOrDefault(x => x.Length > 0 && x.Length <= 200);
            if (flagged is not null) return flagged;

            var rally = doc.DocumentNode
                .Descendants()
                .Where(x => x.NodeType == HtmlNodeType.Element && x.ChildNodes.Count <= 3)
                .Select(x => CleanText(x.InnerText))
                .FirstOrDefault(x => x.Length > 0 && x.Length <= 200 && x.Contains("rally point", StringComparison.OrdinalIgnoreCase));
            if (rally is not null) return rally;

            // 2026-12-08 (capture): while the hero is away the Explore buttons are greyed out and the reason is the hero state line,
            // e.g. "Your hero is on its way back to the village Trak. Arrival in 00:06:01 at 08:34".
            // Only while Explore really is greyed out: on a normal page the same block reads "Hero is currently in village X", which
            // is no reason for anything (GetBlockedMessage_NormalPage_Null).
            var explore = GetAdventureButton(doc);
            if (explore is null || !IsExploreDisabled(explore)) return null;
            var state = doc.DocumentNode
                .Descendants("div")
                .FirstOrDefault(x => x.HasClass("heroState"));
            if (state is null) return null;
            var stateText = System.Text.RegularExpressions.Regex.Replace(CleanMarks(CleanText(state.InnerText)), "\\s+", " ");
            return stateText.Length is > 0 and <= 200 ? stateText : null;
        }

        private static bool ClassContains(HtmlNode node, string part)
        {
            var value = node.GetAttributeValue("class", "");
            return value.Contains(part, StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanText(string text)
        {
            return System.Net.WebUtility.HtmlDecode(text).Trim();
        }

        public static HtmlNode? GetContinueButton(HtmlDocument doc)
        {
            var continueButton = doc.DocumentNode
                .Descendants("button")
                .FirstOrDefault(x => x.HasClass("continue"));
            return continueButton;
        }

        public static string GetAdventureInfo(HtmlNode node)
        {
            // adventureTableBodyRow/td/buton
            var trNode = node.ParentNode.ParentNode;
            var difficult = GetAdventureDifficult(trNode);
            var coordinates = GetAdventureCoordinates(trNode);

            return $"{difficult} - {coordinates}";
        }

        // 2026-12-08 (capture): the row is <td class="place"><img class="natar_village" alt="Natarian village">, <td class="distance">
        // "<LRO>10<PDF> fields", <td class="duration">.. <div class="duration">00:21:26</div>, <td class="difficulty"><div
        // class="iconWrapper"><i class="difficulty_normal"></i></div>. The old code read tdList[3].FirstChild's alt: that is the
        // iconWrapper div, so the difficulty always printed "unknown", and the distance carried invisible direction marks.
        private static string GetAdventureDifficult(HtmlNode node)
        {
            var icon = node.Descendants("i")
                .SelectMany(x => x.GetAttributeValue("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(x => x.StartsWith("difficulty_", StringComparison.OrdinalIgnoreCase));
            if (icon is not null) return icon["difficulty_".Length..];

            // Old markup (alt text on the first child of the 4th cell).
            var tdList = node.Descendants("td").ToArray();
            if (tdList.Length < 4 || tdList[3].FirstChild is null) return "unknown";
            return tdList[3].FirstChild.GetAttributeValue("alt", "unknown");
        }

        private static string GetAdventureCoordinates(HtmlNode node)
        {
            var distance = node.Descendants("td").FirstOrDefault(x => x.HasClass("distance"));
            if (distance is not null)
            {
                var place = node.Descendants("img").Select(x => x.GetAttributeValue("alt", "")).FirstOrDefault(x => x.Length > 0);
                var text = CleanMarks(System.Net.WebUtility.HtmlDecode(distance.InnerText)).Trim();
                return string.IsNullOrEmpty(place) ? text : $"{text} ({place})";
            }

            var tdList = node.Descendants("td").ToArray();
            if (tdList.Length < 2) return "[~|~]";
            return CleanMarks(tdList[1].InnerText);
        }

        // Left-to-right / right-to-left embedding marks (U+202A..U+202E, U+2066..U+2069) the game puts around numbers.
        public static string CleanMarks(string text)
        {
            return new string(text.Where(c => !(c >= '\u202A' && c <= '\u202E') && !(c >= '\u2066' && c <= '\u2069')).ToArray());
        }
    }
}