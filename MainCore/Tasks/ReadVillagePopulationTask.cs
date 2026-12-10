using MainCore.Commands.Features.VillageSort;
using MainCore.Notifications;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // 2026-12-10, user request: "Sort: population" in the village list / Overview. Population is not in the database, so
    // this one-shot task opens the profile page once and keeps the numbers in memory (VillagePopulationStore). Queued at the
    // front of the account's queue by the two tabs when the population sort is picked and the numbers are missing / older
    // than 3 h; "Read from game" does the same read as its first step.
    //
    // Lifecycle: spawned on demand (like RefreshVillageOverviewTask), NOT bootstrapped in RxQueue by design; it ends with
    // ExecuteAt unchanged, so TimerManager removes it (CLAUDE.md rule 16 - intended). Secondary task (rule 4): a failure is
    // a Warning and Ok, never Retry/Stop; a user pause and a dead browser pass through.
    [Handler]
    public static partial class ReadVillagePopulationTask
    {
        public sealed class Task : AccountTask
        {
            public Task(AccountId accountId) : base(accountId)
            {
            }

            protected override string TaskName => "Read village population";
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            IChromeBrowser browser,
            IRxQueue rxQueue,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var result = await VillagePopulationReader.ReadAsync(browser, logger, cancellationToken);
            if (result.IsFailed)
            {
                if (result.HasError<BrowserClosed>() || result.HasError<Cancel>()) return result;

                logger.Warning("Village population: could not be read ({Reason}) - the population sort keeps its last numbers.",
                    string.Join(" | ", result.Errors.Select(x => x.Message).Where(x => !string.IsNullOrWhiteSpace(x))));
                return Result.Ok();
            }

            // lets the Villages tab rebuild its list with the new numbers (the Overview table refreshes itself every 15 s)
            rxQueue.Enqueue(new VillagesModified(task.AccountId));
            return Result.Ok();
        }
    }
}
