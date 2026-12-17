namespace MainCore.Errors
{
    // 2026-12-08 (CLAUDE.md rule 4): a secondary task (supply, celebration, demolish, send crop, hero-revive NPC step ...) must never
    // turn "a page could not be opened" into Stop - Stop pauses the WHOLE account (no Attack check / Dodge / Defend until the user
    // resumes; Smithy cost one account ~5 h on 2026-11-06). Defer logs the reasons and answers Skip, so the task is given up
    // quietly. The caller sets task.ExecuteAt (or a busy-until) FIRST when the task has to come back (rule 16); a task that ends
    // with ExecuteAt unchanged is removed and queued again by whatever normally queues it.
    //
    // Passed through unchanged: the user's pause (Cancel / a cancelled token) and a dead browser (BrowserClosed), which the
    // behaviors and TimerManager handle on their own.
    public static class SecondaryFailure
    {
        public static bool MustPassThrough(Result failed, CancellationToken cancellationToken)
        {
            return cancellationToken.IsCancellationRequested
                || failed.HasError<Cancel>()
                || failed.HasError<BrowserClosed>();
        }

        public static Result Defer(Result failed, CancellationToken cancellationToken, ILogger logger, string what)
        {
            if (MustPassThrough(failed, cancellationToken)) return failed;

            var reasons = string.Join(" | ", failed.Reasons.Select(x => x.Message).Where(x => !string.IsNullOrWhiteSpace(x)));
            logger.Warning("{What}: {Reasons} - giving this run up, not stopping the account.", what, reasons.Length > 0 ? reasons : "no reason given");
            return Skip.Error.WithErrors(failed.Errors);
        }
    }
}
