using System.Text.RegularExpressions;

namespace MainCore.Parsers
{
    // 2026-12-10: population of each own village, read from the player's profile page (/profile). The page carries the
    // game data of its React view as JSON in a script: villages[] = {"id":22459,"name":"T-5X-1001","tribeId":3,"mapId":66724,
    // "population":991,...}. "id" is the village id the bot stores (data-did of the village list), so the numbers can be
    // matched to the database without names. The visible table has the numbers too (td.inhabitants) but only the map id,
    // not the village id, hence the JSON. Plain string in, plain dictionary out (no HtmlAgilityPack), so the pure-test
    // harness can run it.
    public static class ProfileVillagesParser
    {
        private static readonly Regex VillageEntry = new(
            "\\{\"id\":(?<id>\\d+),\"name\":\"(?:[^\"\\\\]|\\\\.)*\",\"tribeId\":\\d+,\"mapId\":\\d+,\"population\":(?<pop>\\d+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // village id -> population. Empty when the page has no such data (not the profile page, or not loaded yet).
        public static Dictionary<int, int> GetPopulations(string? html)
        {
            var result = new Dictionary<int, int>();
            if (string.IsNullOrEmpty(html)) return result;

            foreach (Match match in VillageEntry.Matches(html))
            {
                if (int.TryParse(match.Groups["id"].Value, out var id) && int.TryParse(match.Groups["pop"].Value, out var population))
                {
                    result[id] = population;
                }
            }
            return result;
        }
    }
}
