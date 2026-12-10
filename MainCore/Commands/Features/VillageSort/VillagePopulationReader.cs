namespace MainCore.Commands.Features.VillageSort
{
    // 2026-12-10: one page visit - /profile - and the population of every own village goes into VillagePopulationStore.
    // Shared by ReadVillagePopulationTask and RefreshVillageOverviewTask. It never opens a dialog or clicks anything, so a
    // failure leaves nothing behind except the browser sitting on another page (every task navigates on its own).
    //
    // Not a Handler: a plain helper, so the callers decide what a failure means (both are secondary tasks and only warn).
    public static class VillagePopulationReader
    {
        public const int PollSeconds = 8;

        public static async Task<Result> ReadAsync(IChromeBrowser browser, ILogger logger, CancellationToken cancellationToken)
        {
            string host;
            try
            {
                host = new Uri(browser.CurrentUrl).GetLeftPart(UriPartial.Authority);
            }
            catch (UriFormatException)
            {
                return Result.Fail($"the browser is not on a game page (URL [{browser.CurrentUrl}])");
            }

            var navigated = await browser.Navigate($"{host}/profile", cancellationToken);
            if (navigated.IsFailed) return navigated;

            // The game data sits in a script of the page, so it is there as soon as the page has loaded; the short poll only
            // covers a navigation that is still settling (browser.Html can throw while one is in flight).
            var populations = new Dictionary<int, int>();
            var deadline = DateTime.UtcNow.AddSeconds(PollSeconds);
            while (true)
            {
                try
                {
                    populations = ProfileVillagesParser.GetPopulations(browser.Html.DocumentNode.OuterHtml);
                }
                catch (BrowserException ex)
                {
                    logger.Debug("Village population: the page was not readable yet ({Message})", ex.Message);
                }

                if (populations.Count > 0 || DateTime.UtcNow >= deadline) break;

                try
                {
                    await System.Threading.Tasks.Task.Delay(500, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return Cancel.Error;
                }
            }

            if (populations.Count == 0)
            {
                return Result.Fail($"the profile page ({browser.CurrentUrl}) holds no village data");
            }

            VillagePopulationStore.Set(populations, DateTime.Now);
            logger.Information("Village population: read {Count} village(s) from the profile page.", populations.Count);
            return Result.Ok();
        }
    }
}
