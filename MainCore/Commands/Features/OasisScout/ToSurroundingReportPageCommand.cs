namespace MainCore.Commands.Features.OasisScout
{
    // Navigates directly to /report/surrounding - same "build the URL from the browser's
    // current host" approach already used by CheckHeroHealthCommand/ToMapCommand.
    [Handler]
    public static partial class ToSurroundingReportPageCommand
    {
        // 2026-12-15: Page 1 = /report/surrounding, Page n > 1 = /report/surrounding?page=n (lazy paging in Oasis scout).
        public sealed record Command(int Page = 1) : ICommand;

        private static async ValueTask<Result> HandleAsync(
            Command command,
            IChromeBrowser browser,
            CancellationToken cancellationToken)
        {
            var currentUrl = new Uri(browser.CurrentUrl);
            var host = currentUrl.GetLeftPart(UriPartial.Authority);

            var url = command.Page > 1 ? $"{host}/report/surrounding?page={command.Page}" : $"{host}/report/surrounding";
            var result = await browser.Navigate(url, cancellationToken);
            if (result.IsFailed) return result;

            static bool PageLoaded(IWebDriver driver)
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(driver.PageSource);
                return SurroundingReportParser.IsSurroundingReportPage(doc);
            }

            result = await browser.Wait(PageLoaded, cancellationToken);
            if (result.IsFailed) return result;

            return Result.Ok();
        }
    }
}
