using System.Web;

namespace MainCore.Commands.Navigate
{
    [Handler]
    public static partial class ToBuildingByLocationCommand
    {
        public sealed record Command(int Location) : ICommand;

        private static async ValueTask<Result> HandleAsync(
           Command command,
           IChromeBrowser browser,
           CancellationToken cancellationToken
           )
        {
            return await ToBuilding(command.Location, browser, cancellationToken);
        }

        public static async ValueTask<Result> ToBuilding(
            int location,
            IChromeBrowser browser,
            CancellationToken cancellationToken)
        {
            var (_, isFailed, element, errors) = await browser.GetElement(doc => GetBuilding(doc, location), cancellationToken);
            if (isFailed) return Result.Fail(errors).WithError($"Failed to find [building at #{location}]");

            var node = GetBuilding(browser.Html, location)!;

            Result result;
            // 2026-12-01: the two plain-click branches go through the bounded recovery ladder (see NavigationClick); the wall
            // branches (URL navigation / script) are unchanged.
            Func<CancellationToken, Task<Result<IWebElement>>>? clickFinder = null;
            if (location > 18 && node.HasClass("g0"))
            {
                if (location == 40) // wall
                {
                    var currentUrl = new Uri(browser.CurrentUrl);
                    var host = currentUrl.GetLeftPart(UriPartial.Authority);
                    await browser.Navigate($"{host}/build.php?id={location}", cancellationToken);
                }
                else
                {
                    var css = $"#villageContent > div.buildingSlot.a{location} > svg > path";
                    clickFinder = ct => browser.GetElement(By.CssSelector(css), ct);
                }
            }
            else
            {
                if (location == 40) // wall
                {
                    var path = node.Descendants("path").FirstOrDefault();
                    if (path is null) return Retry.Error.WithError("Failed to find [wall]");

                    var javascript = path.GetAttributeValue("onclick", "");
                    if (string.IsNullOrEmpty(javascript)) return Retry.Error.WithError("Failed to find [wall's onclick event]");

                    var decodedJs = HttpUtility.HtmlDecode(javascript);

                    result = await browser.ExecuteJsScript(decodedJs);
                    if (result.IsFailed) return result;
                }
                else
                {
                    clickFinder = ct => browser.GetElement(doc => GetBuilding(doc, location), ct);
                }
            }

            if (clickFinder is not null)
            {
                return await NavigationClick.ClickAndWaitAsync(
                    browser,
                    clickFinder,
                    ct => browser.WaitPageChanged(TravianUrl.IsBuilding, "building page", ct),
                    $"Open the building at #{location}",
                    cancellationToken);
            }

            result = await browser.WaitPageChanged(TravianUrl.IsBuilding, "building page", cancellationToken);
            if (result.IsFailed) return result;

            return Result.Ok();
        }

        private static HtmlNode? GetBuilding(HtmlDocument doc, int location)
        {
            if (location < 19) return GetField(doc, location);
            return GetInfrastructure(doc, location);
        }

        private static HtmlNode? GetField(HtmlDocument doc, int location)
        {
            var node = doc.DocumentNode
                   .Descendants("a")
                   .FirstOrDefault(x => x.HasClass($"buildingSlot{location}"));
            return node;
        }

        private static HtmlNode? GetInfrastructure(HtmlDocument doc, int location)
        {
            var tmpLocation = location - 18;
            var div = doc.DocumentNode
                .SelectSingleNode($"//*[@id='villageContent']/div[{tmpLocation}]");
            return div;
        }
    }
}