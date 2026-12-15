using MainCore.Commands.Features.Scheduling;

namespace MainCore.Commands.Features.ParkTroops
{
    // 2026-12-06, user request: before the bot goes to sleep (SleepTask) or before the account's offline hours start
    // (OnlineHoursMask), send the troops the user ticked to an unoccupied oasis whose coordinate the user gave, 10-20 min
    // ahead. A raid on an empty oasis comes back by itself, so the village stands empty while nobody is watching.
    //
    // This file holds the decisions only (pure, no browser, no database): WHEN the bot goes away, WHEN to send, how often
    // to try again. ParkTroopsTask does the page work. Plain ints and DateTime only, so tools/pure-tests can run it.
    public static class ParkTroopsRules
    {
        public const int DefaultLeadMinMinutes = 10;
        public const int DefaultLeadMaxMinutes = 20;

        // A send needs about 10-30 s (Send troops page, form, confirm). Closer than this to the moment the bot goes away
        // the run is skipped: the sleep would start in the middle of it.
        public const int MinSendRunwaySeconds = 90;

        // Failed send (page did not open in time, a click had no effect): look again this many minutes later, at most
        // MaxAttempts times per "away" moment, and never when that would leave less than the runway.
        public const int RetryMinutes = 3;
        public const int MaxAttempts = 3;

        // The task sleeps in the queue until the send time, but never longer than this, so a changed Sleep time or a
        // changed online-hours mask is noticed.
        public const int MaxWaitMinutes = 60;

        // Nothing to plan (no Sleep task and every hour online) or the setting is incomplete.
        public const int IdleRecheckMinutes = 30;
        public const int MisconfiguredRecheckMinutes = 60;

        // Two "away" moments closer than this are the same one (the Sleep task's time can move by seconds).
        public const int SameAwayToleranceMinutes = 5;

        // 2026-12-07, user request: the troops must leave TOGETHER, so Oasis scout (which sends troops and the hero to oases
        // and keeps them out for hours) is held 30-45 min before the park send (one random value per away moment) until
        // the bot is away. Troops it sent earlier are home again by then.
        public const int DefaultOasisHoldMinMinutes = 30;
        public const int DefaultOasisHoldMaxMinutes = 45;

        public enum AwayKind
        {
            Sleep,
            OfflineHours,
        }

        public readonly record struct AwayMoment(DateTime At, AwayKind Kind);

        public enum Step
        {
            WaitUntil,
            SendNow,
            TooLate,
        }

        public readonly record struct Decision(Step Step, DateTime SendFrom);

        // The next moment the bot stops working: the earlier of the Sleep task's start (null = no Sleep task queued) and the
        // next offline hour of the mask. A moment that is already now or past is not "next": a Sleep task that is overdue
        // is about to run and the plan is made again after it; an offline hour that has begun means the task is not
        // running at all. Null when there is nothing to plan for.
        public static AwayMoment? NextAway(DateTime? sleepAt, int onlineMask, DateTime now)
        {
            AwayMoment? best = null;

            if (sleepAt is { } sleep && sleep > now)
            {
                best = new AwayMoment(sleep, AwayKind.Sleep);
            }

            var offline = NextOfflineBoundary(onlineMask, now);
            if (offline is { } boundary && boundary > now && (best is null || boundary < best.Value.At))
            {
                best = new AwayMoment(boundary, AwayKind.OfflineHours);
            }

            return best;
        }

        // First offline hour boundary AFTER now. OnlineHoursRules.NextOfflineStart answers "now" when the current hour is
        // already offline; from there the next stretch starts after the next online hour.
        public static DateTime? NextOfflineBoundary(int onlineMask, DateTime now)
        {
            DateTime? from = OnlineHoursRules.IsOnline(onlineMask, now.Hour)
                ? now
                : OnlineHoursRules.NextOnlineStart(onlineMask, now);
            if (from is null) return null;

            return OnlineHoursRules.NextOfflineStart(onlineMask, from.Value);
        }

        public static bool SameAway(DateTime a, DateTime b)
            => Math.Abs((a - b).TotalMinutes) < SameAwayToleranceMinutes;

        // One random lead per "away" moment, 1 minute at least; a max below the min is lifted to it.
        public static int PickLeadMinutes(int minMinutes, int maxMinutes, Random random)
        {
            var min = Math.Max(minMinutes, 1);
            var max = Math.Max(maxMinutes, min);
            return random.Next(min, max + 1);
        }

        // 2026-12-09: one random Oasis-scout hold per away moment, from the village settings (ParkTroopsOasisHoldMin/MaxMinutes).
        // Unlike the lead, 0 is allowed (= Oasis scout is held only from the send time on); a max below the min is lifted to it.
        public static int PickHoldMinutes(int minMinutes, int maxMinutes, Random random)
        {
            var min = Math.Max(minMinutes, 0);
            var max = Math.Max(maxMinutes, min);
            return random.Next(min, max + 1);
        }

        // Until when Oasis scout must stay quiet for this village, or null when it may run. The hold starts
        // holdMinutes before the send time (away - lead) and ends just after the away moment.
        public static DateTime? OasisHoldUntil(DateTime awayAt, int leadMinutes, int holdMinutes, DateTime now)
        {
            var sendFrom = awayAt.AddMinutes(-Math.Max(leadMinutes, 1));
            var holdFrom = sendFrom.AddMinutes(-Math.Max(holdMinutes, 0));
            var holdUntil = awayAt.AddMinutes(1);
            return now >= holdFrom && now < holdUntil ? holdUntil : null;
        }

        public static Decision Decide(DateTime awayAt, int leadMinutes, DateTime now)
        {
            var sendFrom = awayAt.AddMinutes(-Math.Max(leadMinutes, 1));
            if (now < sendFrom) return new Decision(Step.WaitUntil, sendFrom);
            if ((awayAt - now).TotalSeconds < MinSendRunwaySeconds) return new Decision(Step.TooLate, sendFrom);
            return new Decision(Step.SendNow, sendFrom);
        }

        // When the task should look again while it waits for the send time.
        public static DateTime WaitTarget(DateTime sendFrom, DateTime now)
        {
            var cap = now.AddMinutes(MaxWaitMinutes);
            return sendFrom < cap ? sendFrom : cap;
        }

        // After the send (or after giving up) nothing is left to do for this "away" moment: come back just after it.
        public static DateTime NextRunAfterDone(DateTime awayAt, DateTime now)
        {
            var afterAway = awayAt.AddMinutes(1);
            var soon = now.AddMinutes(1);
            return afterAway > soon ? afterAway : soon;
        }

        // A failed send is tried again only while enough time remains before the bot goes away.
        public static bool CanRetry(int attemptsSoFar, DateTime awayAt, DateTime now)
        {
            if (attemptsSoFar >= MaxAttempts) return false;
            var retryAt = now.AddMinutes(RetryMinutes);
            return (awayAt - retryAt).TotalSeconds >= MinSendRunwaySeconds;
        }

        // The settings are usable: switch on, at least one troop slot ticked, a target given. (0|0) is the default of an
        // unset coordinate and counts as "not given".
        public static bool IsConfigured(bool enabled, int slotsMask, int x, int y)
        {
            if (!enabled) return false;
            if (SelectedSlots(slotsMask).Count == 0) return false;
            return !(x == 0 && y == 0);
        }

        // Bit (slot - 1) of the mask, slots 1-10, tribe-relative (same convention as DodgeTroopSlotsMask).
        public static List<int> SelectedSlots(int mask)
        {
            var slots = new List<int>();
            for (var slot = 1; slot <= 10; slot++)
            {
                if ((mask & (1 << (slot - 1))) != 0) slots.Add(slot);
            }
            return slots;
        }

        // Everything that is at home in the ticked slots. A slot with nothing at home is left out.
        public static Dictionary<int, long> TroopAmounts(IEnumerable<int> slots, Func<int, long> availableAtHome)
        {
            var amounts = new Dictionary<int, long>();
            foreach (var slot in slots)
            {
                var available = availableAtHome(slot);
                if (available > 0) amounts[slot] = available;
            }
            return amounts;
        }

        // 2026-12-15 (live log: 6 troop types, 6 h 23 min one way to (41|14), back 16:26 although the bot was online again at
        // 09:00): how long the troops are still away after the bot works again. Null = they are back in time (or no online time
        // is known). Raids cannot be recalled after 90 s, so the only cure is a nearer oasis / fewer slow troop types.
        public const int LateReturnToleranceMinutes = 30;

        public static TimeSpan? LateBy(DateTime back, DateTime? onlineAgain)
        {
            if (onlineAgain is null) return null;
            var late = back - onlineAgain.Value;
            return late > TimeSpan.FromMinutes(LateReturnToleranceMinutes) ? late : null;
        }

        // "Back home about ..." for the log: the oasis is as far away on the way back as on the way there.
        public static DateTime ReturnEstimate(DateTime now, DateTime arrival)
            => arrival > now ? arrival + (arrival - now) : now;
    }
}
