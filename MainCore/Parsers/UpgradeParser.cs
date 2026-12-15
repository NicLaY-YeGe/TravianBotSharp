using System.Net;

namespace MainCore.Parsers
{
    public static class UpgradeParser
    {
        private static HtmlNode GetContractNode(HtmlDocument doc, BuildingEnums building)
        {
            var node = doc.GetElementbyId($"contract_building{(int)building}"); // building
            node ??= doc.GetElementbyId("contract"); // site
            return node;
        }

        public static List<HtmlNode> GetRequiredResource(HtmlDocument doc, BuildingEnums building)
        {
            var node = GetContractNode(doc, building);

            if (node is null) return [];
            var resourceWrapper = node.Descendants("div")
                .FirstOrDefault(x => x.HasClass("resourceWrapper"));
            if (resourceWrapper is null) return [];

            var resources = resourceWrapper.Descendants("div")
                .Where(x => x.HasClass("resource"))
                .ToList();

            if (resources.Count != 5) return [];
            return resources;
        }

        public static TimeSpan GetTimeWhenEnoughResource(HtmlDocument doc, BuildingEnums building)
        {
            var node = GetContractNode(doc, building);

            if (node is null) return TimeSpan.Zero;

            var errorMessage = node.Descendants("div")
                .FirstOrDefault(x => x.HasClass("errorMessage"));
            if (errorMessage is null) return TimeSpan.Zero;
            var timer = errorMessage.Descendants("span")
                .FirstOrDefault(x => x.HasClass("timer"));
            if (timer is null) return TimeSpan.Zero;
            var time = timer.GetAttributeValue("value", 0);
            return TimeSpan.FromSeconds(time);
        }

        // 2026-10-26: the text of the red "upgrade blocked" line of the contract ("Increase crop production.",
        // real capture of a Grain Mill with negative crop production). Empty when there is none.
        public static string GetBlockedMessage(HtmlDocument doc, BuildingEnums building)
        {
            var node = GetContractNode(doc, building);
            if (node is null) return "";
            var errorMessage = node.Descendants("div")
                .FirstOrDefault(x => x.HasClass("errorMessage"));
            return errorMessage is null ? "" : WebUtility.HtmlDecode(errorMessage.InnerText).Trim();
        }

        public static HtmlNode? GetConstructButton(HtmlDocument doc, BuildingEnums building)
        {
            if (building.IsResourceField()) return GetUpgradeButton(doc);

            var contract_building = doc.GetElementbyId($"contract_building{(int)building}");
            if (contract_building is null) return null;

            var button = contract_building
                .Descendants("button")
                .FirstOrDefault(x => x.HasClass("new"));
            return button;
        }

        public static HtmlNode? GetSpecialUpgradeButton(HtmlDocument doc)
        {
            var upgradeButtonsContainer = doc.DocumentNode
                .Descendants("div")
                .FirstOrDefault(x => x.HasClass("upgradeButtonsContainer"));
            if (upgradeButtonsContainer is null) return null;

            var button = upgradeButtonsContainer
                .Descendants("button")
                .FirstOrDefault(x => x.HasClass("videoFeatureButton") && x.HasClass("green"));
            return button;
        }

        // 2026-12-12 (real capture, Academy in GOP 00:46:35, saved as Parsers/Upgrade/AcademyQueueFull.html): with every construction
        // slot busy the page offers NO normal "Upgrade" button (class "build"), only the gold "Construct with master builder" one
        // (class "builder", costs gold) next to a disabled video button. That is "the construction queue is full", not a missing
        // button: HandleUpgradeCommand answers it at once with a planned wait instead of waiting 12 s and dumping the page.
        public static bool IsQueueFullPage(HtmlDocument doc)
        {
            var container = doc.DocumentNode.Descendants("div")
                .FirstOrDefault(x => x.HasClass("upgradeButtonsContainer"));
            if (container is null) return false;

            // Missing resources show the same button picture (gold "builder" + disabled video button, no "build" button - see
            // MarketplaceWithoutResource.html) but with a red errorMessage INSIDE div.upgradeBlocked: that is NOT a full queue.
            // (The Academy capture has an errorMessage too, further down in a research block - it must not count.)
            var blocked = doc.DocumentNode.Descendants("div").FirstOrDefault(x => x.HasClass("upgradeBlocked"));
            if (blocked is not null && blocked.Descendants("div").Any(x => x.HasClass("errorMessage"))) return false;

            var buttons = container.Descendants("button").ToList();
            return buttons.Any(x => x.HasClass("builder")) && !buttons.Any(x => x.HasClass("build"));
        }

        public static HtmlNode? GetUpgradeButton(HtmlDocument doc)
        {
            var upgradeButtonsContainer = doc.DocumentNode.Descendants("div")
               .FirstOrDefault(x => x.HasClass("upgradeButtonsContainer"));
            if (upgradeButtonsContainer is null) return null;

            var button = upgradeButtonsContainer.Descendants("button")
                .FirstOrDefault(x => x.HasClass("build"));
            return button;
        }
    }
}