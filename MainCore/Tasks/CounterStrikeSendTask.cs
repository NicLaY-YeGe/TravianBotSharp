using MainCore.Commands.Features.CounterStrike;
using MainCore.Commands.Features.DodgeTroop;
using MainCore.Commands.Features.SyncAttack;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // 2026-12-18 (user request, counter-strike): created by CounterStrikePlanTask for ONE attacker village.
    // ExecuteAt = ConfirmAt - PrepLeadSeconds: the task starts early, opens the Rally Point send form, fills
    // it, reaches the confirmation screen and then SendTroopsCommand holds the final click until ConfirmAt
    // (never earlier; later than ConfirmAt + MaxLate/2 = abandoned). Failures return Skip (never Retry: a
    // retry after the planned second only produces a wrong arrival). The task is TimerManager "priority"
    // and has a reserved queue window, so nothing else runs when the click is due.
    [Handler]
    public static partial class CounterStrikeSendTask
    {
        public const int PrepLeadSeconds = 60;

        public sealed class Task : VillageTask
        {
            public int TargetX { get; }
            public int TargetY { get; }
            public DateTime ConfirmAt { get; }
            public DateTime ImpactAt { get; }
            public int MaxLateSeconds { get; }
            public double PlannedTravelSeconds { get; }
            public DateTime? WakeFrom { get; private set; }
            public DateTime? WakeUntil { get; private set; }

            public void SetWakeWindow(DateTime from, DateTime until)
            {
                WakeFrom = from;
                WakeUntil = until;
            }

            public override bool BypassOnlineHours => WakeFrom is not null;
            public override DateTime? WakeStart => WakeFrom;
            public override DateTime? WakeEnd => WakeUntil;

            public Task(AccountId accountId, VillageId villageId, int targetX, int targetY, DateTime confirmAt, DateTime impactAt, int maxLateSeconds, double plannedTravelSeconds)
                : base(accountId, villageId)
            {
                TargetX = targetX;
                TargetY = targetY;
                ConfirmAt = confirmAt;
                ImpactAt = impactAt;
                MaxLateSeconds = maxLateSeconds;
                PlannedTravelSeconds = plannedTravelSeconds;
                ExecuteAt = confirmAt.AddSeconds(-PrepLeadSeconds);
            }

            protected override string TaskName => $"Counter-strike on ({TargetX}|{TargetY})";

            public override string Key => KeyFor(AccountId, VillageId, TargetX, TargetY);
        }

        public static string KeyFor(AccountId accountId, VillageId villageId, int x, int y) => $"{accountId}-{villageId}-counterstrike-{x}|{y}";

        private static async ValueTask<Result> HandleAsync(
            Task task,
            AppDbContext context,
            IChromeBrowser browser,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var accountId = task.AccountId;
            var villageId = task.VillageId;
            var reservationKey = -villageId.Value;

            try
            {
                if (!context.BooleanByName(accountId, AccountSettingEnums.EnableCounterStrike)) return Skip.Error;

                var now = DateTime.Now;
                var maxLate = Math.Max(1, task.MaxLateSeconds);
                // ConfirmAt was fixed by the plan; past ConfirmAt + maxLate/2 the arrival would be outside the window.
                if (now > task.ConfirmAt.AddSeconds(maxLate / 2.0))
                {
                    logger.Warning("Counter-strike on ({X}|{Y}): the click time {Confirm:HH:mm:ss} has already passed - not sent.", task.TargetX, task.TargetY, task.ConfirmAt);
                    return Skip.Error;
                }

                var tribe = (TribeEnums)context.ByName(accountId, AccountSettingEnums.Tribe);
                if (tribe == TribeEnums.Any)
                {
                    logger.Warning("Counter-strike: tribe is not set in Account Setting - not sent.");
                    return Skip.Error;
                }

                var slots = RallyPointTroopSlots.GetSlots(tribe);
                var configured = new Dictionary<int, long>();
                for (var slot = 1; slot <= Math.Min(10, slots.Count); slot++)
                {
                    var setting = (AccountSettingEnums)((int)AccountSettingEnums.CounterStrikeTroop1 + slot - 1);
                    var amount = context.ByName(accountId, setting);
                    if (amount > 0) configured[slot] = amount;
                }
                if (configured.Count == 0)
                {
                    logger.Warning("Counter-strike: no troop amounts are configured - not sent.");
                    return Skip.Error;
                }

                var toPageResult = await toSendTroopsPageCommand.HandleAsync(new(villageId), cancellationToken);
                if (toPageResult.IsFailed) return Skip.Error.WithErrors(toPageResult.Errors);

                // Not enough troops at home: send what is there (a smaller strike beats none).
                var amounts = new Dictionary<int, long>();
                foreach (var (slot, wanted) in configured)
                {
                    var available = RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, slot);
                    var send = Math.Min(wanted, available);
                    if (send < wanted)
                    {
                        logger.Warning("Counter-strike: slot {Slot} has only {Available} of {Wanted} troops at home.", slot, available, wanted);
                    }
                    if (send > 0) amounts[slot] = send;
                }
                if (amounts.Count == 0)
                {
                    logger.Warning("Counter-strike on ({X}|{Y}): no troops at home in the configured slots - not sent.", task.TargetX, task.TargetY);
                    return Skip.Error;
                }

                var timeoutSeconds = (int)Math.Ceiling((task.ConfirmAt - DateTime.Now).TotalSeconds) + 45;
                var sendResult = await sendTroopsCommand.HandleAsync(
                    new(villageId, task.TargetX, task.TargetY, RallyPointEventTypeEnums.AttackNormal, amounts,
                        Confirm: true,
                        TimeoutSeconds: Math.Max(timeoutSeconds, 20),
                        ConfirmAt: task.ConfirmAt,
                        ConfirmMaxLateSeconds: maxLate / 2.0,
                        OnTravelSeconds: measured =>
                        {
                            var diff = measured - task.PlannedTravelSeconds;
                            if (Math.Abs(diff) > 1)
                            {
                                logger.Warning("Counter-strike: our travel time on the confirmation screen is {Measured:0.0} s, the plan used {Planned:0.0} s ({Diff:+0.0;-0.0} s) - the arrival will be off by about that much.",
                                    measured, task.PlannedTravelSeconds, diff);
                            }
                        }),
                    cancellationToken);
                if (sendResult.IsFailed)
                {
                    if (cancellationToken.IsCancellationRequested) return Cancel.Error;
                    logger.Warning("Counter-strike from village {VillageId} to ({X}|{Y}) failed: {Errors}", villageId, task.TargetX, task.TargetY,
                        string.Join(" | ", sendResult.Errors.Select(e => e.Message)));
                    return Skip.Error.WithErrors(sendResult.Errors);
                }

                CounterStrikeMemory.MarkFired(accountId.Value, task.TargetX, task.TargetY, task.ImpactAt, DateTime.Now);
                logger.Information("Counter-strike sent from village {VillageId} to ({X}|{Y}); planned arrival {Arrival:HH:mm:ss.f}, server shows {Server}.",
                    villageId, task.TargetX, task.TargetY, task.ConfirmAt.AddSeconds(task.PlannedTravelSeconds), sendResult.Value);
                return Result.Ok();
            }
            finally
            {
                AttackReservationStore.Clear(accountId.Value, reservationKey);
            }
        }
    }
}
