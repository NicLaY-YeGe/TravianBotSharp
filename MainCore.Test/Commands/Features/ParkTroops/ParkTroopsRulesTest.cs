using MainCore.Commands.Features.ParkTroops;
using MainCore.Commands.Features.Scheduling;

namespace MainCore.Test.Commands.Features.ParkTroops
{
    public class ParkTroopsRulesTest
    {
        // Hours 8..22 online (08:00-22:59), 23 and 0..7 offline.
        private static int DayMask()
        {
            var mask = 0;
            for (var hour = 8; hour <= 22; hour++) mask |= 1 << hour;
            return mask;
        }

        private static readonly DateTime Noon = new(2026, 12, 6, 12, 30, 0);

        [Fact]
        public void NextAway_SleepBeforeOfflineHours_IsTheSleep()
        {
            var sleep = new DateTime(2026, 12, 6, 18, 0, 0);
            var away = ParkTroopsRules.NextAway(sleep, DayMask(), Noon);
            away.ShouldNotBeNull();
            away!.Value.At.ShouldBe(sleep);
            away.Value.Kind.ShouldBe(ParkTroopsRules.AwayKind.Sleep);
        }

        [Fact]
        public void NextAway_OfflineHoursBeforeSleep_IsTheOfflineBoundary()
        {
            var sleep = new DateTime(2026, 12, 7, 3, 0, 0);
            var away = ParkTroopsRules.NextAway(sleep, DayMask(), Noon);
            away!.Value.At.ShouldBe(new DateTime(2026, 12, 6, 23, 0, 0));
            away.Value.Kind.ShouldBe(ParkTroopsRules.AwayKind.OfflineHours);
        }

        [Fact]
        public void NextAway_NoSleepTaskAndAllHoursOnline_IsNull()
        {
            ParkTroopsRules.NextAway(null, OnlineHoursRules.AllHours, Noon).ShouldBeNull();
        }

        [Fact]
        public void NextAway_NoSleepTask_UsesTheOfflineHours()
        {
            var away = ParkTroopsRules.NextAway(null, DayMask(), Noon);
            away!.Value.At.ShouldBe(new DateTime(2026, 12, 6, 23, 0, 0));
        }

        [Fact]
        public void NextAway_AllHoursOnline_UsesTheSleep()
        {
            var sleep = new DateTime(2026, 12, 6, 20, 15, 0);
            var away = ParkTroopsRules.NextAway(sleep, OnlineHoursRules.AllHours, Noon);
            away!.Value.At.ShouldBe(sleep);
            away.Value.Kind.ShouldBe(ParkTroopsRules.AwayKind.Sleep);
        }

        [Fact]
        public void NextAway_OverdueSleepIsIgnored()
        {
            var overdue = Noon.AddMinutes(-2);
            var away = ParkTroopsRules.NextAway(overdue, OnlineHoursRules.AllHours, Noon);
            away.ShouldBeNull();
        }

        [Fact]
        public void NextOfflineBoundary_OnlineNow_IsTonight()
        {
            ParkTroopsRules.NextOfflineBoundary(DayMask(), Noon).ShouldBe(new DateTime(2026, 12, 6, 23, 0, 0));
        }

        [Fact]
        public void NextOfflineBoundary_OfflineNow_IsTheNextEveningNotNow()
        {
            var night = new DateTime(2026, 12, 7, 2, 10, 0);
            ParkTroopsRules.NextOfflineBoundary(DayMask(), night).ShouldBe(new DateTime(2026, 12, 7, 23, 0, 0));
        }

        [Fact]
        public void NextOfflineBoundary_NeverOnline_IsNull()
        {
            ParkTroopsRules.NextOfflineBoundary(0, Noon).ShouldBeNull();
        }

        [Fact]
        public void Decide_BeforeTheSendTime_Waits()
        {
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            var decision = ParkTroopsRules.Decide(away, 15, new DateTime(2026, 12, 6, 22, 0, 0));
            decision.Step.ShouldBe(ParkTroopsRules.Step.WaitUntil);
            decision.SendFrom.ShouldBe(new DateTime(2026, 12, 6, 22, 45, 0));
        }

        [Fact]
        public void Decide_InsideTheWindow_SendsNow()
        {
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            ParkTroopsRules.Decide(away, 15, new DateTime(2026, 12, 6, 22, 45, 0)).Step.ShouldBe(ParkTroopsRules.Step.SendNow);
            ParkTroopsRules.Decide(away, 15, new DateTime(2026, 12, 6, 22, 58, 0)).Step.ShouldBe(ParkTroopsRules.Step.SendNow);
        }

        [Fact]
        public void Decide_LessThanTheRunwayLeft_IsTooLate()
        {
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            ParkTroopsRules.Decide(away, 15, new DateTime(2026, 12, 6, 22, 58, 45)).Step.ShouldBe(ParkTroopsRules.Step.TooLate);
        }

        [Fact]
        public void WaitTarget_IsCappedAtAnHour()
        {
            var sendFrom = Noon.AddHours(5);
            ParkTroopsRules.WaitTarget(sendFrom, Noon).ShouldBe(Noon.AddMinutes(ParkTroopsRules.MaxWaitMinutes));
            ParkTroopsRules.WaitTarget(Noon.AddMinutes(20), Noon).ShouldBe(Noon.AddMinutes(20));
        }

        [Fact]
        public void NextRunAfterDone_IsJustAfterTheAwayMoment_AndAlwaysInTheFuture()
        {
            var away = Noon.AddMinutes(10);
            ParkTroopsRules.NextRunAfterDone(away, Noon).ShouldBe(away.AddMinutes(1));
            ParkTroopsRules.NextRunAfterDone(Noon.AddSeconds(-30), Noon).ShouldBe(Noon.AddMinutes(1));
        }

        [Fact]
        public void CanRetry_NeedsAttemptsAndTimeLeft()
        {
            var away = Noon.AddMinutes(12);
            ParkTroopsRules.CanRetry(1, away, Noon).ShouldBeTrue();
            ParkTroopsRules.CanRetry(ParkTroopsRules.MaxAttempts, away, Noon).ShouldBeFalse();
            // 4 minutes left: a retry in 3 minutes would leave 60 s, below the runway.
            ParkTroopsRules.CanRetry(1, Noon.AddMinutes(4), Noon).ShouldBeFalse();
        }

        [Fact]
        public void IsConfigured_NeedsSwitchSlotAndCoordinate()
        {
            ParkTroopsRules.IsConfigured(true, 0b101, 12, -7).ShouldBeTrue();
            ParkTroopsRules.IsConfigured(false, 0b101, 12, -7).ShouldBeFalse();
            ParkTroopsRules.IsConfigured(true, 0, 12, -7).ShouldBeFalse();
            ParkTroopsRules.IsConfigured(true, 0b101, 0, 0).ShouldBeFalse();
            ParkTroopsRules.IsConfigured(true, 0b101, 0, 5).ShouldBeTrue();
            ParkTroopsRules.IsConfigured(true, 0b101, -3, 0).ShouldBeTrue();
        }

        [Fact]
        public void SelectedSlots_ReadsTheBitsOfSlots1To10()
        {
            string.Join(",", ParkTroopsRules.SelectedSlots(0b1000000101)).ShouldBe("1,3,10");
            ParkTroopsRules.SelectedSlots(0).ShouldBeEmpty();
            ParkTroopsRules.SelectedSlots(1 << 10).ShouldBeEmpty();
        }

        [Fact]
        public void TroopAmounts_TakesEverythingAtHome_AndSkipsEmptySlots()
        {
            var home = new Dictionary<int, long> { [1] = 120, [2] = 0, [3] = 8 };
            var amounts = ParkTroopsRules.TroopAmounts(new[] { 1, 2, 3, 4 }, slot => home.GetValueOrDefault(slot));
            amounts.Count.ShouldBe(2);
            amounts[1].ShouldBe(120);
            amounts[3].ShouldBe(8);
        }

        [Fact]
        public void ReturnEstimate_IsAsFarBackAsItWasThere()
        {
            var arrival = Noon.AddMinutes(40);
            ParkTroopsRules.ReturnEstimate(Noon, arrival).ShouldBe(Noon.AddMinutes(80));
            ParkTroopsRules.ReturnEstimate(Noon, Noon.AddMinutes(-1)).ShouldBe(Noon);
        }

        [Fact]
        public void PickLeadMinutes_StaysInsideTheRange_AndRepairsBadInput()
        {
            for (var seed = 0; seed < 50; seed++)
            {
                var lead = ParkTroopsRules.PickLeadMinutes(10, 20, new Random(seed));
                lead.ShouldBeInRange(10, 20);
            }
            ParkTroopsRules.PickLeadMinutes(0, 0, new Random(1)).ShouldBe(1);
            ParkTroopsRules.PickLeadMinutes(15, 5, new Random(1)).ShouldBe(15);
        }

        [Fact]
        public void PickHoldMinutes_StaysInTheRangeAndAllowsZero()
        {
            for (var seed = 0; seed < 50; seed++)
            {
                ParkTroopsRules.PickHoldMinutes(30, 45, new Random(seed)).ShouldBeInRange(30, 45);
            }
            ParkTroopsRules.PickHoldMinutes(0, 0, new Random(1)).ShouldBe(0);
            ParkTroopsRules.PickHoldMinutes(-5, -1, new Random(1)).ShouldBe(0);
            ParkTroopsRules.PickHoldMinutes(20, 5, new Random(1)).ShouldBe(20);
        }

        [Fact]
        public void OasisHoldUntil_ZeroHoldStartsAtTheSendTime()
        {
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            // lead 15 -> send 22:45, hold 0 -> hold from 22:45
            ParkTroopsRules.OasisHoldUntil(away, 15, 0, new DateTime(2026, 12, 6, 22, 44, 0)).ShouldBeNull();
            ParkTroopsRules.OasisHoldUntil(away, 15, 0, new DateTime(2026, 12, 6, 22, 45, 0)).ShouldBe(away.AddMinutes(1));
        }

        [Fact]
        public void OasisHoldUntil_HoldsFromBeforeTheSendTimeUntilJustAfterAway()
        {
            var away = new DateTime(2026, 12, 6, 23, 0, 0);
            // lead 15 -> send 22:45, hold 40 -> hold from 22:05
            ParkTroopsRules.OasisHoldUntil(away, 15, 40, new DateTime(2026, 12, 6, 22, 4, 0)).ShouldBeNull();
            ParkTroopsRules.OasisHoldUntil(away, 15, 40, new DateTime(2026, 12, 6, 22, 5, 0)).ShouldBe(away.AddMinutes(1));
            ParkTroopsRules.OasisHoldUntil(away, 15, 40, new DateTime(2026, 12, 6, 22, 59, 0)).ShouldBe(away.AddMinutes(1));
            ParkTroopsRules.OasisHoldUntil(away, 15, 40, away.AddMinutes(1)).ShouldBeNull();
        }

        [Fact]
        public void SameAway_ToleratesSecondsOfDrift()
        {
            var a = new DateTime(2026, 12, 6, 23, 0, 0);
            ParkTroopsRules.SameAway(a, a.AddSeconds(40)).ShouldBeTrue();
            ParkTroopsRules.SameAway(a, a.AddMinutes(20)).ShouldBeFalse();
        }

        [Fact]
        public void LateBy_ReportsOnlyAReturnWellAfterTheBotIsOnline()
        {
            var online = new DateTime(2026, 12, 15, 9, 0, 0);
            ParkTroopsRules.LateBy(new DateTime(2026, 12, 15, 16, 26, 0), online).ShouldBe(TimeSpan.FromMinutes(446));
            ParkTroopsRules.LateBy(new DateTime(2026, 12, 15, 9, 20, 0), online).ShouldBeNull(); // inside the tolerance
            ParkTroopsRules.LateBy(new DateTime(2026, 12, 15, 8, 0, 0), online).ShouldBeNull();  // back before
            ParkTroopsRules.LateBy(new DateTime(2026, 12, 15, 16, 26, 0), null).ShouldBeNull();   // no online time known
        }
    }
}
