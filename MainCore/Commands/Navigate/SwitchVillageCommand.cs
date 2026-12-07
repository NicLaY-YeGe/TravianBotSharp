namespace MainCore.Commands.Navigate
{
    [Handler]
    public static partial class SwitchVillageCommand
    {
        public sealed record Command(VillageId VillageId) : IVillageCommand;

        private static async ValueTask<Result> HandleAsync(
           Command command,
           IChromeBrowser browser,
           CancellationToken cancellationToken
           )
        {
            var villageId = command.VillageId;

            var villageNode = VillagePanelParser.GetVillageNode(browser.Html, villageId);
            if (villageNode is null) return Skip.Error.WithError("Village not found");

            if (VillagePanelParser.IsActive(villageNode)) return Result.Ok();

            // 2026-12-01: click + wait with the bounded recovery ladder (see NavigationClick); it used to wait 180 s for the
            // village to turn active even when the click had no effect (4 x 180 s on 2026-12-01 10:02-10:16, account paused).
            static bool VillageChanged(IWebDriver driver, VillageId villageId)
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(driver.PageSource);

                var node = VillagePanelParser.GetVillageNode(doc, villageId);
                return node is not null && VillagePanelParser.IsActive(node);
            }

            return await NavigationClick.ClickAndWaitAsync(
                browser,
                async ct =>
                {
                    var node = VillagePanelParser.GetVillageNode(browser.Html, villageId);
                    // A Skip here would drop the task (rule 16); after a reload the panel can be missing because the session is gone,
                    // and a Retry lets the account behaviour notice the login page and sign in again.
                    if (node is null) return Retry.Error.WithError("Village panel not found on the page (page not loaded or logged out?)").ToResult<IWebElement>();
                    return await browser.GetElement(By.XPath(node.StableXPath()), ct);
                },
                ct => browser.Wait(driver => VillageChanged(driver, villageId), ct),
                $"Switch to village {villageId}",
                cancellationToken);
        }
    }
}