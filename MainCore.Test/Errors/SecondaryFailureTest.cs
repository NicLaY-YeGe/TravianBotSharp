using FluentResults;
using MainCore.Errors;

namespace MainCore.Test.Errors
{
    // 2026-12-08 (CLAUDE.md rule 4): a secondary task never turns a failure into Stop.
    public class SecondaryFailureTest
    {
        [Fact]
        public void PlainFailure_IsDeferredNotStopped()
        {
            var failed = Result.Fail("page could not be opened");
            SecondaryFailure.MustPassThrough(failed, CancellationToken.None).ShouldBeFalse();
        }

        [Fact]
        public void UserPause_PassesThrough()
        {
            SecondaryFailure.MustPassThrough(Result.Fail(Cancel.Error), CancellationToken.None).ShouldBeTrue();
        }

        [Fact]
        public void CancelledToken_PassesThrough()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            SecondaryFailure.MustPassThrough(Result.Fail("x"), cts.Token).ShouldBeTrue();
        }

        [Fact]
        public void DeadBrowser_PassesThrough()
        {
            SecondaryFailure.MustPassThrough(BrowserClosed.Error, CancellationToken.None).ShouldBeTrue();
        }
    }
}
