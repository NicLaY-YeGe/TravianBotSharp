using MainCore.Commands.Features.DodgeTroop;
using MainCore.Commands.Features.OasisScout;
using MainCore.Commands.Features.StartAdventure;
using MainCore.Commands.Features.SyncAttack;
using MainCore.Commands.NextExecute;
using MainCore.Tasks.Base;

namespace MainCore.Tasks
{
    // 2026-09-15, user request ("hero canlandırma" conversation's follow-up): on each run,
    // reads this village's /report/surrounding oasis-plunder reports, dedupes to unique
    // coordinates within OasisScoutMaxDistance, and works outward from the nearest one:
    //   - animals present: estimate their total attack power (AnimalPower, a deliberately
    //     rough table - see its own comment) against the hero's real current attack power
    //     (GetHeroAttackPowerCommand); send the hero ALONE only if that estimate is under
    //     OasisScoutHeroPowerThreshold% of the hero's power, otherwise skip this oasis.
    //   - empty: send a random(OasisScoutMinTroops, OasisScoutMaxTroops) amount of the
    //     configured OasisScoutTroopSlot unit.
    //
    // No per-oasis cooldown (explicit user choice, 2026-09-15) - every run re-checks every
    // candidate's LIVE state fresh, since animal populations regenerate over time anyway.
    // Failures for one candidate oasis (tile wouldn't open, not enough troops right now, hero
    // already busy elsewhere, server rejected the send) are logged and skipped - they do NOT
    // fail the whole task/pause the bot, since running out of troops or a single bad tile is
    // routine for an unattended scan (same philosophy as RaidListTask's insufficient-troops
    // handling). Only a failure to load /report/surrounding itself propagates upward, since
    // that's a real navigation/parsing problem worth pausing on.
    [Handler]
    public static partial class OasisScoutTask
    {
        public sealed class Task : VillageTask
        {
            public Task(AccountId accountId, VillageId villageId) : base(accountId, villageId)
            {
            }

            protected override string TaskName => "Oasis scout";

            public override bool CanStart(AppDbContext context)
            {
                return context.BooleanByName(VillageId, VillageSettingEnums.EnableOasisScout);
            }
        }

        private static async ValueTask<Result> HandleAsync(
            Task task,
            ISettingService settingService,
            AppDbContext context,
            IOasisCoordinateStore oasisCoordinateStore,
            INeverAttackStore neverAttackStore,
            IChromeBrowser browser,
            ToSurroundingReportPageCommand.Handler toSurroundingReportPageCommand,
            ToMapTileCommand.Handler toMapTileCommand,
            CloseTileDialogCommand.Handler closeTileDialogCommand,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            GetHeroAttackPowerCommand.Handler getHeroAttackPowerCommand,
            CheckHeroHealthCommand.Handler checkHeroHealthCommand,
            NextExecuteOasisScoutTaskCommand.Handler nextExecuteOasisScoutTaskCommand,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var villageId = task.VillageId;

            // 2026-12-07, user request: the troops of "Park troops" must leave together, so this village's Oasis scout is held
            // from 30-45 min before the park send until the bot is away. ExecuteAt moves first (rule 16).
            var parkHoldUntil = MainCore.Commands.Features.ParkTroops.ParkTroopsMemory.OasisHoldUntil(villageId.Value, DateTime.Now);
            if (parkHoldUntil is { } holdUntil)
            {
                task.ExecuteAt = holdUntil.AddSeconds(Random.Shared.Next(5, 60));
                logger.Information("Oasis scout in {VillageId}: held for Park troops (troops must be at home), looking again at {Time:HH:mm}.", villageId, task.ExecuteAt);
                return Result.Ok();
            }

            // 2026-10-25, user decision: with the hero below the same minimum health the adventure uses
            // (MinHeroHealthPercent, 0 = no restriction) Oasis scout does not run at all - no page
            // visits, no sends - and looks again later. In the 2026-10-24 log the hero stood at 0% and
            // every run spent 5-6 oasis tiles on sends that could only fail. The reading is shared
            // with StartAdventureTask (HeroHealthReader), so this costs at most one hero page load
            // per ten minutes for the whole account. A health page that cannot be read is treated as
            // "not safe to send" for this run (never as healthy); defensive/secondary rule: it never
            // fails the task (CLAUDE.md rule 4), only a closed browser or a user pause pass through.
            //
            // 2026-12-18 (user report: "kahraman ölüyken diğer askerler vaha yağmasına çıkmıyor"): the gate used to end the whole
            // run, so with a dead / weak hero the ordinary troops stayed home too. Now it only takes the HERO out of the run
            // (heroBlockedByHealth -> heroAway below): empty oases still get their troops, animal oases get the animal troops
            // when those are configured. A health reading that fails is still never taken as "healthy".
            var heroBlockedByHealth = false;
            var minHeroHealthPercent = settingService.ByName(task.AccountId, AccountSettingEnums.MinHeroHealthPercent);
            if (minHeroHealthPercent > 0)
            {
                var healthResult = await HeroHealthReader.GetAsync(task.AccountId, checkHeroHealthCommand, cancellationToken);
                if (healthResult.IsFailed)
                {
                    if (healthResult.HasError<BrowserClosed>() || healthResult.HasError<Cancel>())
                    {
                        return Result.Fail(healthResult.Errors);
                    }

                    heroBlockedByHealth = true;
                    logger.Warning(
                        "Oasis scout: could not read the hero's health ({Error}) - the hero stays home this run, the troops go on.",
                        healthResult.Errors.FirstOrDefault()?.Message);
                }

                else if (HeroHealthGate.IsBelowMinimum(healthResult.Value, minHeroHealthPercent))
                {
                    heroBlockedByHealth = true;
                    logger.Information(
                        "Oasis scout: hero health {HealthPercent}% is below the configured minimum {MinPercent}% - the hero stays home this run, the troops go on.",
                        healthResult.Value, minHeroHealthPercent);
                }
            }

            var maxDistance = settingService.ByName(villageId, VillageSettingEnums.OasisScoutMaxDistance);
            var troopSlot = settingService.ByName(villageId, VillageSettingEnums.OasisScoutTroopSlot);
            var minTroops = settingService.ByName(villageId, VillageSettingEnums.OasisScoutMinTroops);
            var maxTroops = settingService.ByName(villageId, VillageSettingEnums.OasisScoutMaxTroops);
            var powerThresholdPercent = settingService.ByName(villageId, VillageSettingEnums.OasisScoutHeroPowerThreshold);

            // 2026-11-02: troops for oases WITH animals (own slot/amount; slot 0 = off). Used when the hero cannot be sent.
            var animalTroopSlot = settingService.ByName(villageId, VillageSettingEnums.OasisScoutAnimalTroopSlot);
            var animalMinTroops = settingService.ByName(villageId, VillageSettingEnums.OasisScoutAnimalMinTroops);
            var animalMaxTroops = settingService.ByName(villageId, VillageSettingEnums.OasisScoutAnimalMaxTroops);
            var animalMaxPower = settingService.ByName(villageId, VillageSettingEnums.OasisScoutAnimalMaxPower);
            var animalTroopsConfigured = animalTroopSlot > 0 && animalMaxTroops > 0;

            var reportResult = await toSurroundingReportPageCommand.HandleAsync(new(), cancellationToken);
            if (reportResult.IsFailed) return reportResult;

            var coordinates = SurroundingReportParser.GetUniqueOasisCoordinates(browser.Html, maxDistance);

            // 2026-12-15 (lazy paging): too few different oases on page 1 -> read page 2 (and 3), merged by tile.
            var extraPages = 0;
            var firstPageCount = coordinates.Count;
            while (OasisScoutRules.NeedsMorePages(coordinates.Count, extraPages, SurroundingReportParser.HasNextPage(browser.Html)))
            {
                extraPages++;
                var pageResult = await toSurroundingReportPageCommand.HandleAsync(new(extraPages + 1), cancellationToken);
                if (pageResult.IsFailed)
                {
                    if (pageResult.HasError<BrowserClosed>() || pageResult.HasError<Cancel>()) return pageResult;
                    logger.Information("Oasis scout in {VillageId}: report page {Page} could not be read ({Error}) - using what was read.", villageId, extraPages + 1, DescribeFailure(pageResult));
                    break;
                }

                coordinates = SurroundingReportParser.MergeUnique(
                    coordinates.Concat(SurroundingReportParser.GetUniqueOasisCoordinates(browser.Html, maxDistance)), maxDistance);
            }

            // 2026-12-18 (user request): typed oasis coordinates join the candidates (and never-attack ones leave them).
            var village = context.Villages.FirstOrDefault(v => v.Id == villageId.Value);
            var typedOases = oasisCoordinateStore.GetCoordinates(task.AccountId);
            var beforeMerge = coordinates.Count;
            coordinates = OasisScoutRules.MergeTyped(coordinates, typedOases, village?.X ?? 0, village?.Y ?? 0,
                (cx, cy) => neverAttackStore.IsBlocked(task.AccountId, cx, cy));
            if (typedOases.Count > 0)
            {
                logger.Information("Oasis scout in {VillageId}: {Typed} typed oasis coordinate(s) in the list, candidates {Before} -> {After}.", villageId, typedOases.Count, beforeMerge, coordinates.Count);
            }

            if (extraPages > 0)
            {
                logger.Information(
                    "Oasis scout in {VillageId}: page 1 held {First} oasis(es) within {MaxDistance} fields - read {Extra} more page(s), now {Total}.",
                    villageId, firstPageCount, maxDistance, extraPages, coordinates.Count);
            }
            if (coordinates.Count == 0)
            {
                // 2026-11-25: say WHY it is empty. The parser used to skip every row on the newer servers
                // (links are /map?x=..&y=.., not karte.php) and the log only said "no oasis reports" for days.
                var pageRows = SurroundingReportParser.GetRows(browser.Html);
                var oasisEvents = pageRows.Count(SurroundingReportParser.IsOasisRow);
                var readable = SurroundingReportParser.GetOasisReportRows(browser.Html);
                var nearest = readable.Count > 0 ? readable.Min(r => r.Distance).ToString("0.##") : "-";
                logger.Information(
                    "Oasis scout: no oasis reports within {MaxDistance} fields of village {VillageId} (the page held {Rows} row(s), {OasisEvents} oasis event(s), {Readable} with a readable coordinate, nearest {Nearest} fields).",
                    maxDistance, villageId, pageRows.Count, oasisEvents, readable.Count, nearest);

                // Oasis events on the page but none readable = the markup changed again: keep the evidence (once per village per app run).
                if (oasisEvents > readable.Count && DumpedVillages.TryAdd(villageId.Value, 0))
                {
                    await PageDump.SaveAsync(browser, logger, $"surrounding-unreadable-{villageId.Value}");
                }

                await nextExecuteOasisScoutTaskCommand.HandleAsync(new(task), cancellationToken);
                task.ExecuteAt = OasisScoutRules.ParkEmptyRun(DateTime.Now, task.ExecuteAt, Random.Shared.Next(0, OasisScoutRules.EmptyRunJitterMaxMinutes + 1));
                return Result.Ok();
            }

            // Fetched at most once per run (not once per candidate) - it can't change
            // mid-run, and each fetch is a full page navigation, so this saves a round trip
            // per extra oasis checked. Left null if animals never actually need checking
            // (e.g. every candidate this run turns out empty).
            int? heroPower = null;

            // 2026-10-28 (live log A_1201, 7 failures in 6 h): after the hero was sent alone to one oasis, every further animal
            // oasis of the same run tried to send him again - opening the Send troops page (~10 s each) only to find him gone,
            // logged as "failed - Bot skip this task" (the real reason was the second error and was never printed). Once the
            // hero is away (sent now, or reported unavailable) the animal oases of this run are skipped without any page visit;
            // empty oases are unaffected (they use troops).
            var heroAway = heroBlockedByHealth;
            var heroPowerUnreadable = false;

            // 2026-12-12: troop slots found too short this run (Raid list / Park troops use the same troops). No further page
            // visit is made for a short slot; when nothing else can be sent either, the run ends.
            var shortSlots = new HashSet<int>();
            var exhausted = false;
            var heroRejectedAnimals = false; // the last animal oasis was too strong for the hero by power (not because he is away)
            var knownSkipped = 0;

            foreach (var (x, y, distance) in coordinates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (shortSlots.Count > 0
                    && (troopSlot <= 0 || maxTroops <= 0 || shortSlots.Contains(troopSlot))
                    && (!animalTroopsConfigured || shortSlots.Contains(animalTroopSlot))
                    && (heroAway || heroPowerUnreadable))
                {
                    logger.Information("Oasis scout in {VillageId}: the troops at home are used up (slot {Slots}) and the hero is not available - ending this run, the other oases wait for the next one.", villageId, string.Join(",", shortSlots));
                    exhausted = true;
                    break;
                }

                // 2026-12-15: an oasis found not sendable a moment ago is not opened again (map tile ~5 s each).
                if (OasisScoutMemory.IsSkipped(villageId.Value, x, y, DateTime.Now))
                {
                    knownSkipped++;
                    continue;
                }

                var tileResult = await toMapTileCommand.HandleAsync(new(x, y), cancellationToken);
                if (tileResult.IsFailed)
                {
                    logger.Warning("Oasis scout: could not open tile ({X}|{Y}) - {Error}", x, y, DescribeFailure(tileResult));
                    continue;
                }

                if (!OasisTileParser.IsUnoccupiedOasis(browser.Html))
                {
                    logger.Information("Oasis scout: ({X}|{Y}) is no longer an unoccupied oasis - skipping.", x, y);
                    OasisScoutMemory.Remember(villageId.Value, x, y, OasisScoutRules.SkipKind.NoLongerOasis, DateTime.Now);
                    await closeTileDialogCommand.HandleAsync(new(), cancellationToken);
                    continue;
                }

                var animals = OasisTileParser.GetAnimals(browser.Html);

                // 2026-10-24: everything needed from the tile dialog is read; close it so it cannot cover
                // the navigation bar for the next step (see CloseTileDialogCommand).
                await closeTileDialogCommand.HandleAsync(new(), cancellationToken);

                if (animals.Count == 0)
                {
                    if (troopSlot <= 0 || maxTroops <= 0)
                    {
                        logger.Information("Oasis scout: ({X}|{Y}) is empty but no troop slot/amount is configured - skipping.", x, y);
                        continue;
                    }

                    if (shortSlots.Contains(troopSlot)) continue;

                    var amount = minTroops >= maxTroops ? Math.Max(0, minTroops) : Random.Shared.Next(Math.Max(0, minTroops), maxTroops + 1);
                    if (amount <= 0) continue;

                    var emptyAmounts = new Dictionary<int, long> { [troopSlot] = amount };
                    var sendResult = await SendToOasis(
                        villageId, x, y, emptyAmounts, new Dictionary<int, long> { [troopSlot] = minTroops }, false,
                        toSendTroopsPageCommand, sendTroopsCommand, browser, cancellationToken);

                    if (sendResult.IsFailed)
                    {
                        var reason = DescribeFailure(sendResult);
                        if (reason.Contains(NotEnoughTroopsText, StringComparison.OrdinalIgnoreCase))
                        {
                            shortSlots.Add(troopSlot);
                            logger.Information("Oasis scout: troops short for empty oasis ({X}|{Y}) - {Error}. No more sends from slot {Slot} this run.", x, y, reason, troopSlot);
                            continue;
                        }

                        logger.Warning(
                            "Oasis scout: sending {Amount} troops (slot {Slot}) to empty oasis ({X}|{Y}) failed - {Error}",
                            amount, troopSlot, x, y, reason);
                        continue;
                    }

                    amount = (int)emptyAmounts[troopSlot]; // never above the rolled int amount

                    logger.Information(
                        "Oasis scout: sent {Amount} troops (slot {Slot}) to empty oasis ({X}|{Y}), {Distance} fields away.",
                        amount, troopSlot, x, y, distance);
                }
                else
                {
                    var animalPower = AnimalPower.TotalPower(animals);
                    heroRejectedAnimals = false;

                    // 1) The hero first, as before: alone, only while he is at home and the animals are within the threshold.
                    if (!heroAway && !heroPowerUnreadable)
                    {
                        if (heroPower is null)
                        {
                            var powerResult = await getHeroAttackPowerCommand.HandleAsync(new(), cancellationToken);
                            if (powerResult.IsFailed)
                            {
                                if (!animalTroopsConfigured)
                                {
                                    logger.Warning(
                                        "Oasis scout: could not read hero attack power - skipping remaining animal oases this run.");
                                    break;
                                }

                                heroPowerUnreadable = true;
                                logger.Warning(
                                    "Oasis scout: could not read hero attack power - no hero sends this run, animal oases get troops only.");
                            }
                            else
                            {
                                heroPower = powerResult.Value;
                            }
                        }

                        if (heroPower is not null)
                        {
                            var threshold = heroPower.Value * powerThresholdPercent / 100.0;

                            if (animalPower > threshold)
                            {
                                logger.Information(
                                    "Oasis scout: ({X}|{Y}) estimated animal power {AnimalPower} exceeds threshold {Threshold:F0} (hero power {HeroPower}, {Percent}%) - too risky for the hero.",
                                    x, y, animalPower, threshold, heroPower, powerThresholdPercent);
                                heroRejectedAnimals = true;
                            }
                            else
                            {
                                var heroResult = await SendToOasis(
                                    villageId, x, y, new Dictionary<int, long>(), new Dictionary<int, long>(), true,
                                    toSendTroopsPageCommand, sendTroopsCommand, browser, cancellationToken);

                                if (heroResult.IsFailed)
                                {
                                    var reason = DescribeFailure(heroResult);
                                    if (reason.Contains(HeroUnavailableText, StringComparison.OrdinalIgnoreCase))
                                    {
                                        // Routine (hero out on an oasis, an adventure or another movement): remember it for the rest of the run.
                                        heroAway = true;
                                        logger.Information("Oasis scout: the hero is not at home ({X}|{Y}) - {Error}", x, y, reason);
                                    }
                                    else
                                    {
                                        logger.Warning("Oasis scout: sending hero to ({X}|{Y}) failed - {Error}", x, y, reason);
                                    }
                                }
                                else
                                {
                                    heroAway = true;
                                    logger.Information(
                                        "Oasis scout: sent hero alone to ({X}|{Y}) - estimated animal power {AnimalPower} within threshold {Threshold:F0}.",
                                        x, y, animalPower, threshold);
                                    continue;
                                }
                            }
                        }
                    }

                    // 2) Troops (2026-11-02): the hero is away, too weak for these animals, or could not be sent.
                    if (!animalTroopsConfigured)
                    {
                        if (heroAway) logger.Information("Oasis scout: ({X}|{Y}) has animals, but the hero is {Why} and no animal troops are configured - skipping.", x, y, heroBlockedByHealth ? "not fit (health)" : "already away this run");
                        if (heroRejectedAnimals) OasisScoutMemory.Remember(villageId.Value, x, y, OasisScoutRules.SkipKind.TooStrong, DateTime.Now);
                        continue;
                    }

                    if (animalMaxPower > 0 && animalPower > animalMaxPower)
                    {
                        logger.Information(
                            "Oasis scout: ({X}|{Y}) estimated animal power {AnimalPower} is above the troop limit {Limit} - skipping.",
                            x, y, animalPower, animalMaxPower);
                        OasisScoutMemory.Remember(villageId.Value, x, y,
                            heroRejectedAnimals ? OasisScoutRules.SkipKind.TooStrong : OasisScoutRules.SkipKind.HeroAwayOverTroopLimit, DateTime.Now);
                        continue;
                    }

                    var animalAmount = animalMinTroops >= animalMaxTroops
                        ? Math.Max(0, animalMinTroops)
                        : Random.Shared.Next(Math.Max(0, animalMinTroops), animalMaxTroops + 1);
                    if (animalAmount <= 0) continue;
                    if (shortSlots.Contains(animalTroopSlot)) continue;

                    var animalAmounts = new Dictionary<int, long> { [animalTroopSlot] = animalAmount };
                    var troopResult = await SendToOasis(
                        villageId, x, y, animalAmounts, new Dictionary<int, long> { [animalTroopSlot] = animalMinTroops }, false,
                        toSendTroopsPageCommand, sendTroopsCommand, browser, cancellationToken);

                    if (troopResult.IsFailed)
                    {
                        var reason = DescribeFailure(troopResult);
                        if (reason.Contains(NotEnoughTroopsText, StringComparison.OrdinalIgnoreCase))
                        {
                            shortSlots.Add(animalTroopSlot);
                            logger.Information("Oasis scout: troops short for oasis with animals ({X}|{Y}) - {Error}. No more sends from slot {Slot} this run.", x, y, reason, animalTroopSlot);
                            continue;
                        }

                        logger.Warning(
                            "Oasis scout: sending {Amount} troops (slot {Slot}) to oasis with animals ({X}|{Y}) failed - {Error}",
                            animalAmount, animalTroopSlot, x, y, reason);
                        continue;
                    }

                    animalAmount = (int)animalAmounts[animalTroopSlot]; // never above the rolled int amount

                    logger.Information(
                        "Oasis scout: sent {Amount} troops (slot {Slot}) to oasis with animals ({X}|{Y}) - estimated animal power {AnimalPower}, {Distance} fields away.",
                        animalAmount, animalTroopSlot, x, y, animalPower, distance);
                }
            }

            if (knownSkipped > 0)
            {
                logger.Information("Oasis scout in {VillageId}: {Count} oasis(es) already found not sendable were not opened again.", villageId, knownSkipped);
            }

            await nextExecuteOasisScoutTaskCommand.HandleAsync(new(task), cancellationToken);
            if (exhausted)
            {
                task.ExecuteAt = OasisScoutRules.ExhaustedRun(DateTime.Now, task.ExecuteAt, Random.Shared.Next(0, 11));
                logger.Information("Oasis scout in {VillageId}: no troops and no hero available - next look at {Time:HH:mm}.", villageId, task.ExecuteAt);
            }

            return Result.Ok();
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> DumpedVillages = new();

        private const string HeroUnavailableText = "hero not available";
        private const string NotEnoughTroopsText = "not enough troops in slot";

        // The first error of a Skip/Retry result is its generic text ("Bot skip this task"); the useful reason is the
        // error added after it, which the old log lines never showed. Generic "Bot ..." texts are dropped.
        private static string DescribeFailure(Result result)
        {
            var messages = result.Errors
                .Select(e => e.Message)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct()
                .ToList();
            var specific = messages.Where(m => !m.StartsWith("Bot ", StringComparison.Ordinal)).ToList();
            var shown = specific.Count > 0 ? specific : messages;
            return shown.Count == 0 ? "no reason given" : string.Join("; ", shown);
        }

        // Own time limit for opening the Send troops page (ToDorf + building + tab switch normally ~3 s).
        private const int NavigationTimeoutSeconds = 45;

        // Pre-checks troop/hero availability against the currently loaded Send Troops page
        // BEFORE calling SendTroopsCommand, same as RaidListTask does - SendTroopsCommand's
        // own internal availability check returns a generic Retry-class error (shared with
        // every other caller, where running short really should pause the bot), which here
        // would be indistinguishable from a real problem. Returning Skip.Error here instead
        // lets the caller's own log-and-continue loop treat "not enough troops/hero busy
        // right now" as routine.
        private static async Task<Result> SendToOasis(
            VillageId villageId, int x, int y,
            Dictionary<int, long> troopAmounts, Dictionary<int, long> minAmounts, bool includeHero,
            ToSendTroopsPageCommand.Handler toSendTroopsPageCommand,
            SendTroopsCommand.Handler sendTroopsCommand,
            IChromeBrowser browser,
            CancellationToken cancellationToken)
        {
            // 2026-10-24: the navigation used to wait up to 180 s per element (about 20 stalls of 3-9 minutes in
            // one 8 h log). A send is routine work, so it gets its own limit and is skipped when it is exceeded.
            using var navigationCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            navigationCts.CancelAfter(TimeSpan.FromSeconds(NavigationTimeoutSeconds));
            Result toPageResult;
            try
            {
                toPageResult = await toSendTroopsPageCommand.HandleAsync(new(villageId), navigationCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Skip.Error.WithError($"village {villageId}: opening the Send troops page took longer than {NavigationTimeoutSeconds}s");
            }

            if (toPageResult.IsFailed)
            {
                if (navigationCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    return Skip.Error.WithError($"village {villageId}: opening the Send troops page took longer than {NavigationTimeoutSeconds}s");
                }
                return toPageResult;
            }

            // 2026-12-12: fewer troops at home than the random amount is routine (Raid list shares the slot); send what is there
            // when it is still at least the configured minimum (OasisScoutRules.TroopsToSend), otherwise report the shortage.
            foreach (var slot in troopAmounts.Keys.ToList())
            {
                var amount = troopAmounts[slot];
                if (amount <= 0) continue;

                var available = RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, slot);
                var floor = minAmounts.TryGetValue(slot, out var min) ? min : amount;
                var toSend = OasisScoutRules.TroopsToSend(amount, floor, available);
                if (toSend <= 0)
                {
                    return Skip.Error.WithError($"village {villageId}: {NotEnoughTroopsText} {slot} (wants {amount}, at least {Math.Max(floor, 1)}, has {available})");
                }

                troopAmounts[slot] = toSend;
            }

            if (includeHero)
            {
                const int heroSlot = 11;
                var heroAvailable = RallyPointSendTroopsParser.GetAvailableTroopCount(browser.Html, heroSlot);
                if (heroAvailable < 1)
                {
                    return Skip.Error.WithError($"village {villageId}: {HeroUnavailableText} (already on an adventure/other movement?)");
                }
            }

            var sendResult = await sendTroopsCommand.HandleAsync(
                new(villageId, x, y, RallyPointEventTypeEnums.AttackRaid, troopAmounts, Confirm: true, IncludeHero: includeHero, TimeoutSeconds: 60),
                cancellationToken);
            if (sendResult.IsFailed) return Result.Fail(sendResult.Errors);

            return Result.Ok();
        }
    }
}
