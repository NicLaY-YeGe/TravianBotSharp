namespace MainCore.Commands.Navigate
{
    [Handler]
    public static partial class ToDorfCommand
    {
        public sealed record Command(int Dorf) : ICommand;

        private static async ValueTask<Result> HandleAsync(
           Command command,
           IChromeBrowser browser,
           CancellationToken cancellationToken
           )
        {
            var dorf = command.Dorf;

            var currentUrl = browser.CurrentUrl;
            var currentDorf = GetCurrentDorf(currentUrl);
            if (dorf == 0)
            {
                if (currentDorf == 0) dorf = 2;
                else dorf = currentDorf;
            }

            if (currentDorf != 0 && dorf == currentDorf)
            {
                return Result.Ok();
            }

            // 2026-12-01: click + wait with the bounded recovery ladder (see NavigationClick): a lost click used to cost the
            // full 45 s page-switch wait (2026-12-01 03:41, 10:02) and the next retry only came after that.
            return await NavigationClick.ClickAndWaitAsync(
                browser,
                ct => browser.GetElement(doc => NavigationBarParser.GetDorfButton(doc, dorf), ct),
                ct => browser.WaitPageChanged(url => dorf == 1 ? TravianUrl.IsDorf1(url) : TravianUrl.IsDorf2(url), $"dorf{dorf}", ct),
                $"Open dorf{dorf}",
                cancellationToken);
        }

        private static int GetCurrentDorf(string url)
        {
            if (TravianUrl.IsDorf1(url)) return 1;
            if (TravianUrl.IsDorf2(url)) return 2;
            return 0;
        }
    }
}