using MainCore.Commands.Features.DodgeTroop;

namespace MainCore.Commands.Features.SyncAttack
{
    // Generalizes DodgeTroop's SendReinforcementCommand: multiple troop slots (not just one),
    // an explicit target X/Y (not just a known village in our DB - the whole point of a rally
    // point send is you can hit ANY map coordinate), and any of the 3 event types.
    //
    // Confirm=false is a PROBE: fills the form and reads the server-computed "if sent now,
    // arrives at X" timestamp from the confirmation screen, then backs out WITHOUT clicking the
    // final confirm button. Travian doesn't reserve/deduct troops until that final click, so
    // backing out (we just navigate to the Rally Point overview tab) leaves the village
    // untouched - this lets SyncAttackPlanTask learn each village's real travel time (accounting
    // for server speed, tribe, artifacts, hero items - anything that affects it) without
    // guessing at a formula. Confirm=true does the exact same thing but actually sends.
    //
    // Both the "Send" click and the final "Confirm" click navigate the page via a
    // window.location.href-style onclick - per CLAUDE.md §2e, a Click() returning success only
    // means WebDriver ran the click, NOT that the server accepted the request (e.g. a stale
    // checksum token can be silently rejected). Both clicks are followed by an explicit
    // page-state check rather than being trusted at face value.
    [Handler]
    public static partial class SendTroopsCommand
    {
        public sealed record Command(
            VillageId VillageId,
            int X,
            int Y,
            RallyPointEventTypeEnums EventType,
            IReadOnlyDictionary<int, long> TroopAmounts,
            bool Confirm,
            // Send the hero along with this movement. Confirmed against a real page capture
            // (Europe Qualification Tournament): the hero row is slot t11, identical markup to
            // the other 10 troop slots. Defaults to false so every existing call site
            // (DodgeTroopTask, SyncAttackPlanTask, SendTroopsAtTimeTask) keeps
            // compiling/behaving unchanged without passing it explicitly.
            bool IncludeHero = false,
            // 2026-10-22: optional hard time limit for the WHOLE send (fill + submit + confirm).
            // Null = the old behaviour (every wait may take up to 3 minutes). Time-critical callers
            // (DodgeTroopTask) pass the seconds left before impact; when it runs out the send is
            // abandoned with Skip, a diagnostic dump is written, and the queue is not held up.
            int? TimeoutSeconds = null,
            // 2026-11-08: catapult target (value of CatapultTargetEnums, 0 = leave the game's
            // "Random"). Chosen on the CONFIRMATION screen, right before the final click, and
            // only when the page has the drop-down and offers the value: it is absent for a
            // movement without catapults and for a raid (catapults do not fire in a raid), and
            // the offered list depends on the Rally Point level. Never a reason to fail the send.
            int CatapultTarget = 0,
            // 2026-12-18 (counter-strike): when set, the final Confirm click is held back until this local
            // time (form filled and the confirmation screen already open, the button resolved), then clicked.
            // Never clicked early. If it is already later than ConfirmAt + ConfirmMaxLateSeconds the send is
            // ABANDONED (Skip, nothing sent) - an arrival outside the allowed window is worse than none.
            DateTime? ConfirmAt = null,
            double ConfirmMaxLateSeconds = 0,
            // Our own travel time to the target, measured on the confirmation screen (seconds).
            Action<double>? OnTravelSeconds = null) : IVillageCommand;

        private static async ValueTask<Result<DateTime?>> HandleAsync(
            Command command,
            IChromeBrowser browser,
            ToRallyPointOverviewCommand.Handler toRallyPointOverviewCommand,
            AppDbContext context,
            INeverAttackStore neverAttackStore,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            // 2026-12-18 (user request): coordinates on the "never attack" list are refused here,
            // the one place every attack / raid send passes through (Raid List, Oasis Scout, Scout
            // auto attack, Sync / Wave Attack, ...) - even an oasis, even a plan the user typed.
            // Reinforcements (Dodge, Supply) are not attacks and stay allowed.
            // Skip, not Retry: retrying a forbidden target can never succeed.
            if (command.EventType is RallyPointEventTypeEnums.AttackNormal or RallyPointEventTypeEnums.AttackRaid)
            {
                var accountIdRaw = context.Villages
                    .Where(x => x.Id == command.VillageId.Value)
                    .Select(x => (int?)x.AccountId)
                    .FirstOrDefault();
                if (accountIdRaw is not null
                    && neverAttackStore.IsBlocked(new AccountId(accountIdRaw.Value), command.X, command.Y))
                {
                    logger.Warning("Village {VillageId}: send to ({X}|{Y}) BLOCKED - the coordinate is on the never-attack list.", command.VillageId, command.X, command.Y);
                    return Skip.Error.WithError(
                        $"Village {command.VillageId}: ({command.X}|{command.Y}) is on the never-attack list, the attack was not sent.");
                }
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (command.TimeoutSeconds is > 0) deadline.CancelAfter(TimeSpan.FromSeconds(command.TimeoutSeconds.Value));

            var result = await SendAsync(command, browser, toRallyPointOverviewCommand, logger, deadline.Token);
            if (result.IsSuccess) return result;

            // A user pause is not a failure to diagnose.
            if (cancellationToken.IsCancellationRequested) return result;

            var timedOutHere = deadline.IsCancellationRequested;
            var timedOutWaiting = result.Errors.Any(e => e.Message.StartsWith("Timed out after", StringComparison.Ordinal));
            if (!timedOutHere && !timedOutWaiting) return result;

            await DumpFailureAsync(browser, logger, command.X, command.Y);

            if (timedOutHere)
            {
                return Skip.Error.WithError(
                    $"Village {command.VillageId}: send to ({command.X}|{command.Y}) did not finish within {command.TimeoutSeconds}s, abandoned.");
            }

            return result;
        }

        // 2026-10-22: the 2026-10-21 17:49 Dodge send and several oasis sends sat in GetElement for
        // up to 180 s with nothing to show why. Keep the evidence: screenshot + page HTML.
        private static async Task DumpFailureAsync(IChromeBrowser browser, ILogger logger, int x, int y)
        {
            try
            {
                var screenshot = await browser.Screenshot();
                var dir = Path.Combine(AppContext.BaseDirectory, "Screenshots");
                Directory.CreateDirectory(dir);
                var htmlFile = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}-sendtroops-{x}_{y}.html");
                await File.WriteAllTextAsync(htmlFile, browser.Html.DocumentNode.OuterHtml);
                logger.Warning("Send to ({X}|{Y}) stalled. Page saved to {Html}, screenshot {Screenshot}, url {Url}.", x, y, htmlFile, screenshot, browser.CurrentUrl);
            }
            catch (Exception ex)
            {
                logger.Warning("Send to ({X}|{Y}) stalled and the page could not be saved: {Message}", x, y, ex.Message);
            }
        }

        private static async ValueTask<Result<DateTime?>> SendAsync(
            Command command,
            IChromeBrowser browser,
            ToRallyPointOverviewCommand.Handler toRallyPointOverviewCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var villageId = command.VillageId;
            var x = command.X;
            var y = command.Y;
            var eventType = command.EventType;
            var troopAmounts = command.TroopAmounts;
            var confirm = command.Confirm;
            var includeHero = command.IncludeHero;
            var catapultTarget = command.CatapultTarget;

            foreach (var (slot, amount) in troopAmounts)
            {
                if (amount <= 0) continue;

                var available = RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, slot);
                if (available < amount)
                {
                    return Retry.Error.WithError(
                        $"Village {villageId}: requested {amount} troops in slot {slot} but only {available} are available.");
                }

                var inputResult = await InputTroopAmount(browser, slot, amount, cancellationToken);
                if (inputResult.IsFailed) return Result.Fail(inputResult.Errors);
            }

            if (includeHero)
            {
                // Hero is slot 11, sent with the exact same input as the other 10 troop slots -
                // see RallyPointSendTroopsParser's comment on GetTroopInput/GetAvailableTroopCount.
                const int heroSlot = 11;
                var heroAvailable = RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, heroSlot);
                if (heroAvailable < 1)
                {
                    return Retry.Error.WithError(
                        $"Village {villageId}: hero was requested for this wave but is not available (already on an adventure/other movement?).");
                }

                var heroResult = await InputTroopAmount(browser, heroSlot, 1, cancellationToken);
                if (heroResult.IsFailed) return Result.Fail(heroResult.Errors);
            }

            var coordResult = await InputCoordinates(browser, x, y, cancellationToken);
            if (coordResult.IsFailed) return Result.Fail(coordResult.Errors);

            var eventResult = await SelectEventType(browser, (int)eventType, cancellationToken);
            if (eventResult.IsFailed) return Result.Fail(eventResult.Errors);

            var sendResult = await ClickSend(browser, cancellationToken);
            if (sendResult.IsFailed) return Result.Fail(sendResult.Errors);

            // Verify the "Send" click actually took us to the confirmation screen (not a
            // silently-rejected request that leaves us on the same form) - see CLAUDE.md §2e.
            // Also watch for the form re-rendering with an error box (e.g. "There is no village
            // at these coordinates.") instead - that's a definitive answer that arrives in
            // seconds, not something worth burning the full timeout waiting out.
            var waitResult = await browser.Wait(driver =>
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(driver.PageSource);
                return RallyPointSendTroopsParser.IsConfirmPage(doc)
                    || RallyPointSendTroopsParser.GetErrorMessage(doc) is not null;
            }, cancellationToken);
            if (waitResult.IsFailed)
            {
                return Stop.Error.WithErrors(waitResult.Errors)
                    .WithError($"Clicked send for village {villageId} but never reached the confirmation screen - the request likely wasn't accepted.");
            }

            var errorMessage = RallyPointSendTroopsParser.GetErrorMessage(browser.Html);
            if (errorMessage is not null)
            {
                // Permanent-for-now (e.g. invalid/no-longer-a-village target): the server has
                // already given its answer, so this is a Skip, not a Stop - the whole bot
                // pausing over one bad target isn't warranted (see RaidListTask's insufficient-
                // troops handling for the same philosophy applied to a different failure mode).
                return Skip.Error.WithError($"Village {villageId}: send to ({x}|{y}) rejected by the server: {errorMessage}");
            }

            DateTime? arrivalTime = null;
            var arrival = RallyPointSendTroopsParser.GetArrivalTimestamp(browser.Html);
            if (arrival is not null)
            {
                arrivalTime = DateTimeOffset.FromUnixTimeSeconds(arrival.Value).LocalDateTime;
            }

            if (command.OnTravelSeconds is not null)
            {
                var measured = RallyPointSendTroopsParser.GetTravelSeconds(browser.Html)
                    ?? (arrivalTime is null ? null : (double?)(arrivalTime.Value - DateTime.Now).TotalSeconds);
                if (measured is > 0) command.OnTravelSeconds(measured.Value);
            }

            if (!confirm)
            {
                logger.Information("Probed village {VillageId} -> ({X}|{Y}): would arrive at {ArrivalTime}.", villageId, x, y, arrivalTime);

                var backResult = await toRallyPointOverviewCommand.HandleAsync(new(villageId), cancellationToken);
                if (backResult.IsFailed) return Result.Fail(backResult.Errors);

                return arrivalTime;
            }

            if (catapultTarget > 0)
            {
                var targetResult = await SelectCatapultTarget(browser, villageId, catapultTarget, logger, cancellationToken);
                if (targetResult.IsFailed) return Result.Fail(targetResult.Errors);
            }

            Result confirmResult;
            if (command.ConfirmAt is { } confirmAt)
            {
                var timedResult = await ClickConfirmAt(browser, toRallyPointOverviewCommand, villageId, confirmAt, command.ConfirmMaxLateSeconds, logger, cancellationToken);
                if (timedResult.IsFailed) return Result.Fail(timedResult.Errors);
                confirmResult = timedResult;
            }
            else
            {
                confirmResult = await ClickConfirm(browser, cancellationToken);
                if (confirmResult.IsFailed) return Result.Fail(confirmResult.Errors);
            }

            // Verify the final "Confirm" click was actually accepted - per CLAUDE.md §2e this is
            // exactly the class of bug that made SmithyUpgradeCommand silently do nothing. A
            // successfully-committed send takes us OFF the confirmation screen; if we're still
            // looking at it, the click was rejected (stale checksum, no longer enough troops,
            // etc.) and nothing was actually sent.
            var confirmWaitResult = await browser.Wait(driver =>
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(driver.PageSource);
                return !RallyPointSendTroopsParser.IsConfirmPage(doc);
            }, cancellationToken);
            if (confirmWaitResult.IsFailed)
            {
                return Stop.Error.WithErrors(confirmWaitResult.Errors)
                    .WithError($"Clicked confirm for village {villageId} but the confirmation screen never went away - the send likely wasn't accepted.");
            }

            logger.Information("Sent troops from village {VillageId} to ({X}|{Y}), arriving {ArrivalTime}.", villageId, x, y, arrivalTime);

            return arrivalTime;
        }

        private static async Task<Result> InputTroopAmount(IChromeBrowser browser, int troopSlot, long amount, CancellationToken cancellationToken)
        {
            var node = RallyPointSendTroopsParser.GetTroopInput(browser.Html, troopSlot);
            if (node is null) return Retry.Error.WithError($"Cannot find troop slot {troopSlot} input.");

            // By name, not by position: the raw positional XPath is what stalled live sends (2026-10-21).
            var (_, isFailed, element, errors) = await browser.GetElement(By.CssSelector($"input[name=\"troop[t{troopSlot}]\"]"), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            return await browser.Input(element, $"{amount}", cancellationToken);
        }

        private static async Task<Result> InputCoordinates(IChromeBrowser browser, int x, int y, CancellationToken cancellationToken)
        {
            var xNode = RallyPointSendTroopsParser.GetXInput(browser.Html);
            if (xNode is null) return Retry.Error.WithError("Cannot find X coordinate input.");

            var (_, xFailed, xElement, xErrors) = await browser.GetElement(By.XPath(xNode.StableXPath()), cancellationToken);
            if (xFailed) return Result.Fail(xErrors);

            var result = await browser.Input(xElement, $"{x}", cancellationToken);
            if (result.IsFailed) return result;

            var yNode = RallyPointSendTroopsParser.GetYInput(browser.Html);
            if (yNode is null) return Retry.Error.WithError("Cannot find Y coordinate input.");

            var (_, yFailed, yElement, yErrors) = await browser.GetElement(By.XPath(yNode.StableXPath()), cancellationToken);
            if (yFailed) return Result.Fail(yErrors);

            return await browser.Input(yElement, $"{y}", cancellationToken);
        }

        private static async Task<Result> SelectEventType(IChromeBrowser browser, int eventType, CancellationToken cancellationToken)
        {
            var node = RallyPointSendTroopsParser.GetEventTypeRadio(browser.Html, eventType);
            if (node is null) return Retry.Error.WithError($"Cannot find movement type option {eventType}.");

            var (_, isFailed, element, errors) = await browser.GetElement(By.CssSelector($"input[name=\"eventType\"][value=\"{eventType}\"]"), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            return await browser.Click(element, cancellationToken);
        }

        private static async Task<Result> ClickSend(IChromeBrowser browser, CancellationToken cancellationToken)
        {
            var node = RallyPointSendTroopsParser.GetSendButton(browser.Html);
            if (node is null) return Retry.Error.WithError("Cannot find the send button.");

            var (_, isFailed, element, errors) = await browser.GetElement(By.XPath(node.StableXPath()), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            return await browser.Click(element, cancellationToken);
        }

        private static async Task<Result> SelectCatapultTarget(IChromeBrowser browser, VillageId villageId, int target, ILogger logger, CancellationToken cancellationToken)
        {
            if (RallyPointSendTroopsParser.GetCatapultTargetSelect(browser.Html) is null)
            {
                // Normal for a village of a Sync Attack that sends no catapults, or a raid/reinforcement.
                logger.Information("Village {VillageId}: catapult target {Target} is set but the confirmation screen has no target drop-down (no catapults in this movement, or not an attack). Sending without it.", villageId, (CatapultTargetEnums)target);
                return Result.Ok();
            }

            if (!RallyPointSendTroopsParser.HasCatapultTargetOption(browser.Html, target))
            {
                // The game lists only what the Rally Point level allows (level 10 for almost everything).
                logger.Warning("Village {VillageId}: the game does not offer {Target} as a catapult target here (Rally Point level too low?). Sending with the game's default (Random).", villageId, (CatapultTargetEnums)target);
                return Result.Ok();
            }

            var (_, isFailed, element, errors) = await browser.GetElement(
                By.CssSelector($"select[name=\"{RallyPointSendTroopsParser.CatapultTargetSelectName}\"]"), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            new SelectElement(element).SelectByValue($"{target}");
            logger.Information("Village {VillageId}: catapult target set to {Target}.", villageId, (CatapultTargetEnums)target);
            return Result.Ok();
        }

        // Counter-strike: resolve the button FIRST, wait for the exact moment, click. Past the allowed lateness the
        // movement is dropped (back to the Rally Point, nothing sent) and a Skip is returned.
        private static async Task<Result> ClickConfirmAt(
            IChromeBrowser browser,
            ToRallyPointOverviewCommand.Handler toRallyPointOverviewCommand,
            VillageId villageId,
            DateTime confirmAt,
            double maxLateSeconds,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var node = RallyPointSendTroopsParser.GetConfirmButton(browser.Html);
            if (node is null) return Retry.Error.WithError("Cannot find the confirm button.");

            var (_, isFailed, element, errors) = await browser.GetElement(By.XPath(node.StableXPath()), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            var wait = confirmAt - DateTime.Now;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);

            var late = (DateTime.Now - confirmAt).TotalSeconds;
            if (late > maxLateSeconds)
            {
                logger.Warning("Village {VillageId}: timed send is {Late:0.0} s past its click time (limit {Limit:0.0} s) - abandoned, nothing was sent.", villageId, late, maxLateSeconds);
                await toRallyPointOverviewCommand.HandleAsync(new(villageId), cancellationToken);
                return Skip.Error.WithError($"Village {villageId}: timed send abandoned, {late:0.0} s past the click time.");
            }

            var clickResult = await browser.Click(element, cancellationToken);
            logger.Information("Village {VillageId}: timed confirm clicked {Late:0.00} s after its planned time.", villageId, Math.Max(0, late));
            return clickResult;
        }

        private static async Task<Result> ClickConfirm(IChromeBrowser browser, CancellationToken cancellationToken)
        {
            var node = RallyPointSendTroopsParser.GetConfirmButton(browser.Html);
            if (node is null) return Retry.Error.WithError("Cannot find the confirm button.");

            var (_, isFailed, element, errors) = await browser.GetElement(By.XPath(node.StableXPath()), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            return await browser.Click(element, cancellationToken);
        }
    }
}
