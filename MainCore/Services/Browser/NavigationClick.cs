namespace MainCore.Services
{
    // 2026-12-01 (live log 2026-12-01): a click on a navigation element was dispatched ("accepted normally" - no overlay) but the
    // page did not react, and the caller then waited 45 s (page switch) or 180 s (village switch) for a change that never came.
    //   03:41:31 ToDorf(2) from the Stable page: no URL change for 45 s; the very next ToDorf click worked in 2 s (a click that
    //            landed before the page's JS was ready is lost).
    //   10:02:10 Rally Point click: no change for 43 s; then four Update village runs x 180 s `villageChanged` (13 min, account
    //            paused). The screenshot of that moment shows the page WITHOUT its stylesheet (giant black SVG shapes): the HTML
    //            arrived, CSS/JS did not, so no click could work until the page was reloaded.
    // Recovery ladder, bounded to about 40 s instead of 3 x 180 s: click and wait 10 s -> click again and wait 10 s -> reload the
    // page, click again and wait 20 s -> Retry. The element is looked up again before every click (a reload replaces the DOM).
    public static class NavigationClick
    {
        public const int FirstWaitSeconds = 10;
        public const int SecondWaitSeconds = 10;
        public const int AfterReloadWaitSeconds = 20;

        public static async Task<Result> ClickAndWaitAsync(
            IChromeBrowser browser,
            Func<CancellationToken, Task<Result<IWebElement>>> findElement,
            Func<CancellationToken, Task<Result>> waitForChange,
            string description,
            CancellationToken cancellationToken)
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                if (cancellationToken.IsCancellationRequested) return Cancel.Error;

                if (attempt == 3)
                {
                    browser.Logger?.Warning("{Description}: no change after two clicks, reloading the page and clicking again.", description);
                    var refresh = await browser.Refresh(cancellationToken);
                    if (refresh.IsFailed) return refresh;
                }

                var found = await findElement(cancellationToken);
                if (found.IsFailed) return Result.Fail(found.Errors);

                var click = await browser.Click(found.Value, cancellationToken);
                if (click.IsFailed) return click;

                var seconds = attempt switch
                {
                    1 => FirstWaitSeconds,
                    2 => SecondWaitSeconds,
                    _ => AfterReloadWaitSeconds,
                };

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(seconds));

                Result waited;
                try
                {
                    waited = await waitForChange(cts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    waited = Cancel.Error;
                }

                if (waited.IsSuccess) return Result.Ok();
                if (cancellationToken.IsCancellationRequested) return Cancel.Error;

                // Only our own time limit is a "nothing happened"; anything else (browser closed, stop) goes up as it is.
                var ownTimeout = cts.IsCancellationRequested;
                if (!ownTimeout) return waited;

                if (attempt < 3)
                {
                    browser.Logger?.Warning("{Description}: the click had no effect after {Seconds}s (attempt {Attempt} of 3).", description, seconds, attempt);
                }
            }

            return Retry.Error.WithError($"{description}: the page did not react to 3 clicks (the last one after a reload).");
        }
    }
}
