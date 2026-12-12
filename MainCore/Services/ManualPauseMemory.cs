using System.Collections.Concurrent;

namespace MainCore.Services
{
    // 2026-12-05 (user decision): an account that the user paused with the Pause button resumes by itself after 30 minutes
    // (two accounts stood paused from 2026-12-04 17:28 until the next morning; the user could not remember pausing them
    // and nothing in the log said who had). Only the Pause BUTTON arms this - a pause caused by an error (Stop / Retry /
    // Cancel result, loop failure) never resumes by itself, because a permanent fault would then spin. Memory only: a
    // restart of the app starts every account fresh anyway. `TaskManager.SetStatus` clears the entry on EVERY status
    // change, so a later Resume / Logout / error pause can never be undone by an old entry.
    public static class ManualPauseMemory
    {
        public const int ResumeAfterMinutes = 30;

        private sealed record Entry(DateTime ResumeAt, bool Announced);

        private static readonly ConcurrentDictionary<int, Entry> Entries = new();

        public static void Set(AccountId accountId, DateTime now)
            => Entries[accountId.Value] = new Entry(now.AddMinutes(ResumeAfterMinutes), false);

        public static void Clear(AccountId accountId) => Entries.TryRemove(accountId.Value, out _);

        public static bool IsArmed(AccountId accountId) => Entries.ContainsKey(accountId.Value);

        public static bool IsDue(AccountId accountId, DateTime now)
            => Entries.TryGetValue(accountId.Value, out var entry) && entry.ResumeAt <= now;

        // True once per pause: the caller writes the "paused by the user, resumes at ..." log line.
        public static bool TryTakeAnnouncement(AccountId accountId, out DateTime resumeAt)
        {
            resumeAt = default;
            if (!Entries.TryGetValue(accountId.Value, out var entry) || entry.Announced) return false;
            Entries[accountId.Value] = entry with { Announced = true };
            resumeAt = entry.ResumeAt;
            return true;
        }
    }
}
