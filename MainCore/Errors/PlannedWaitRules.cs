namespace MainCore.Errors
{
    // 2026-12-07 (live log 2026-12-05): a build job whose prerequisite is already being built returns TWO errors,
    // PrerequisiteBuildingMissing (UpgradeBuildingError) and PrerequisiteBuildingInQueue (NextExecuteError) for the same building
    // and level. The first one made the pair look like a failure ("Barracks level 3 is missing / is in queue" as warnings and
    // "Task Upgrade building failed"), although the task simply waits for the queue. One shared definition of "this is a wait,
    // not a problem" for ErrorLoggingBehavior (command level) and TimerManager (task level).
    public static class PlannedWaitRules
    {
        // A "missing" error that is covered by an "in queue" error for the same prerequisite.
        public static bool IsCoveredPrerequisite(IError error, IReadOnlyCollection<NextExecuteError> nextErrors)
        {
            return error is UpgradeBuildingError missing
                && missing.PrerequisiteLevel > 0
                && nextErrors.Any(x => x.PrerequisiteLevel == missing.PrerequisiteLevel && x.PrerequisiteType == missing.PrerequisiteType);
        }

        // Every reason (the plain Skip marker aside) is an expected wait / expected "nothing to do".
        public static bool IsQuiet(IEnumerable<IError> errors)
        {
            var all = errors.ToList();
            var next = all.OfType<NextExecuteError>().ToList();
            var reasons = all.Where(x => x is not Skip).ToList();
            if (reasons.Count == 0) return false;

            return reasons.All(x =>
                x is NextExecuteError
                or PlannedWaitError
                or MissingResource
                or NoAffordableBuildError
                or NoAdventureError
                || IsCoveredPrerequisite(x, next));
        }
    }
}
