using MainCore.Commands.Features.Scheduling;

namespace MainCore.Commands.Features.UpgradeBuilding
{
    [Handler]
    public static partial class HandleUpgradeCommand
    {
        public sealed record Command(VillageId VillageId, NormalBuildPlan Plan) : IVillageCommand;

        private static async ValueTask<Result> HandleAsync(
            Command command,
            IChromeBrowser browser,
            AppDbContext context,
            ILogger logger,
            CancellationToken cancellationToken
        )
        {
            var (villageId, plan) = command;

            var queueBuilding = context.QueueBuildings
                .Where(x => x.VillageId == villageId.Value)
                .Where(x => x.Location == plan.Location)
                .FirstOrDefault();

            if (queueBuilding is not null)
            {
                logger.Information("{Type} at location {Location} is in queue at level {Level}", queueBuilding.Type, queueBuilding.Location, queueBuilding.Level);
            }
            else
            {
                var building = context.Buildings
               .Where(x => x.VillageId == villageId.Value)
               .Where(x => x.Location == plan.Location)
               .FirstOrDefault();

                if (building is not null)
                {
                    logger.Information("{Type} at location {Location} is at level {Level}", building.Type, building.Location, building.Level);

                    // 2026-10-28 safety net (the plan is normally rejected earlier, see BuildPlanSlotRules): never click Upgrade on
                    // a different building than the plan names.
                    if (BuildPlanSlotRules.IsOccupiedByOtherBuilding(building.Type, building.Level, plan.Type, false))
                    {
                        return Skip.Error.WithError($"{plan.Type} was planned at location {plan.Location}, but it holds {building.Type} level {building.Level} - not upgrading it.");
                    }
                }
            }

            Result result;
            if (context.IsUpgradeable(villageId, plan))
            {
                var isSpecialUpgrade = context.BooleanByName(villageId, VillageSettingEnums.UseSpecialUpgrade);
                var isSpecialUpgradeable = context.IsSpecialUpgradeable(villageId, plan);
                if (isSpecialUpgrade && isSpecialUpgradeable)
                {
                    result = await browser.SpecialUpgrade(plan, logger, cancellationToken);
                    if (result.IsFailed) return ResolveQueueFull(result, context, villageId);
                }
                else
                {
                    result = await browser.Upgrade(plan, logger, cancellationToken);
                    if (result.IsFailed) return ResolveQueueFull(result, context, villageId);
                }
            }
            else
            {
                result = await browser.Construct(plan, logger, cancellationToken);
                if (result.IsFailed) return result;
            }

            return Result.Ok();
        }

        // 2026-12-12: WaitForButton marks "only the master-builder button is offered" with a ConstructionQueueFull error that has no
        // time yet; this gives it one: the earliest known queue end of the village (+ a few seconds), else 3-6 min ahead (the
        // database may not know the queue - that is how the page found it first). Any other result passes through unchanged.
        private static Result ResolveQueueFull(Result result, AppDbContext context, VillageId villageId)
        {
            if (!result.Errors.OfType<NextExecuteError>().Any(x => x.NextExecute == default)) return result;

            var now = DateTime.Now;
            var next = context.QueueBuildings
                .Where(x => x.VillageId == villageId.Value)
                .Where(x => x.CompleteTime > now)
                .OrderBy(x => x.CompleteTime)
                .Select(x => x.CompleteTime)
                .FirstOrDefault();

            next = next == default
                ? now.AddMinutes(Random.Shared.Next(3, 7))
                : next.AddSeconds(Random.Shared.Next(5, 20));

            return Skip.Error.WithError(NextExecuteError.ConstructionQueueFull(next));
        }

        private static bool IsUpgradeable(this AppDbContext context, VillageId villageId, NormalBuildPlan plan)
        {
            return !context.IsEmptySite(villageId, plan.Location);
        }

        private static List<BuildingEnums> UnskippableBuildings = new()
        {
            BuildingEnums.Residence,
            BuildingEnums.Palace,
            BuildingEnums.CommandCenter,
        };

        private static bool IsSpecialUpgradeable(
            this AppDbContext context,
            VillageId villageId,
            NormalBuildPlan plan
        )
        {
            if (UnskippableBuildings.Contains(plan.Type)) return false;

            if (plan.Type.IsResourceField())
            {
                var getBuildingSpec = new GetBuildingSpec(villageId, plan.Location);
                var level = context.Buildings
                    .WithSpecification(getBuildingSpec)
                    .Select(x => x.Level)
                    .FirstOrDefault();
                if (level == 0) return false;
            }
            return true;
        }

        private static bool IsEmptySite(this AppDbContext context, VillageId villageId, int location)
        {
            return context.Buildings
                .Where(x => x.VillageId == villageId.Value)
                .Where(x => x.Location == location)
                .Where(x => x.Type == BuildingEnums.Site || x.Level == -1)
                .Any();
        }

        // 2026-11-17: the Upgrade / Construct button is looked for ButtonWaitSeconds only (it used to be GetElement's 180 s).
        // A page without the button (nothing to click: other state of the building, overlay, slow page) is a Skip with
        // UpgradeBuildingError.UpgradeButtonMissing - UpgradeBuildingTask sets the next look - plus a page dump of what the page held.
        private static async Task<Result> WaitForButton(
            IChromeBrowser browser,
            NormalBuildPlan plan,
            ILogger logger,
            Func<HtmlDocument, HtmlNode?> finder,
            CancellationToken cancellationToken,
            bool detectQueueFull = false)
        {
            var until = DateTime.Now.AddSeconds(UpgradeWaitRules.ButtonWaitSeconds);
            var queueFullSeen = 0;
            while (true)
            {
                if (cancellationToken.IsCancellationRequested) return Cancel.Error;
                try
                {
                    var html = browser.Html;
                    if (finder(html) is not null) return Result.Ok();

                    // 2026-12-12: only the master-builder button = construction queue full. Two looks in a row (a page that is
                    // still being drawn never shows that state), then answer at once: no 12 s wait, no Warning, no page dump.
                    if (detectQueueFull && UpgradeParser.IsQueueFullPage(html))
                    {
                        queueFullSeen++;
                        if (queueFullSeen >= 2)
                        {
                            logger.Information("Upgrade: only the master-builder button is offered for {Type} at location {Location} - the construction queue is full.", plan.Type, plan.Location);
                            return Skip.Error.WithError(NextExecuteError.ConstructionQueueFull(default));
                        }
                    }
                    else
                    {
                        queueFullSeen = 0;
                    }
                }
                catch (BrowserException)
                {
                    // a navigation is in flight: look again
                }

                if (DateTime.Now >= until) break;
                try
                {
                    await Task.Delay(500, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return Cancel.Error;
                }
            }

            string hint;
            try
            {
                hint = UpgradeParser.GetBlockedMessage(browser.Html, plan.Type);
            }
            catch (BrowserException)
            {
                hint = "";
            }
            logger.Warning("Upgrade: no button for {Type} at location {Location} after {Seconds}s (page says \"{Hint}\").", plan.Type, plan.Location, UpgradeWaitRules.ButtonWaitSeconds, hint);
            await PageDump.SaveAsync(browser, logger, "upgrade-button-missing");
            return Skip.Error.WithError(UpgradeBuildingError.UpgradeButtonMissing(plan.Type, plan.Location, hint));
        }

        private static async Task<Result> SpecialUpgrade(
            this IChromeBrowser browser,
            NormalBuildPlan plan,
            ILogger logger,
            CancellationToken cancellationToken
        )
        {
            var waited = await WaitForButton(browser, plan, logger, doc => UpgradeParser.GetSpecialUpgradeButton(doc), cancellationToken, detectQueueFull: true);
            if (waited.IsFailed) return waited;

            var (_, isFailed, element, errors) = await browser.GetElement(doc => UpgradeParser.GetSpecialUpgradeButton(doc), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            var result = await browser.Click(element, cancellationToken);
            if (result.IsFailed) return result;

            result = await browser.HandleAds(cancellationToken);
            if (result.IsFailed) return result;

            return Result.Ok();
        }

        private static async Task<Result> HandleAds(
            this IChromeBrowser browser,
            CancellationToken cancellationToken
        )
        {
            // 2026-10-18 (Playwright): close any ad pop-up tab/window, the main page stays active.
            var closeResult = await browser.CloseExtraTabs();
            if (closeResult.IsFailed) return Result.Fail(closeResult.Errors);

            static bool videoFeatureShown(IWebDriver driver)
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(driver.PageSource);
                return doc.GetElementbyId("videoFeature") is not null;
            }

            var result = await browser.Wait(videoFeatureShown, cancellationToken);
            if (result.IsFailed) return result;

            bool isFailed;
            IWebElement element;
            List<IError> errors;

            var videoFeature = browser.Html.GetElementbyId("videoFeature");
            if (videoFeature.HasClass("infoScreen"))
            {
                (_, isFailed, element, errors) = await browser.GetElement(doc => doc.GetElementbyId("videoFeature").Descendants("div").FirstOrDefault(x => x.HasClass("checkbox")), cancellationToken);
                if (isFailed) return Result.Fail(errors).WithError("Failed to find [Don't show watch ads confirm again] checkbox");

                result = await browser.Click(element, cancellationToken);
                if (result.IsFailed) return result;

                (_, isFailed, element, errors) = await browser.GetElement(doc => doc.GetElementbyId("videoFeature").Descendants("button").FirstOrDefault(x => x.HasClass("green")), cancellationToken);
                if (isFailed) return Result.Fail(errors).WithError("Failed to find [Watch ads] button");

                result = await browser.Click(element, cancellationToken);
                if (result.IsFailed) return result;
            }

            await Task.Delay(Random.Shared.Next(20_000, 25_000), CancellationToken.None);

            (_, isFailed, element, errors) = await browser.GetElement(doc => doc.GetElementbyId("videoFeature"), cancellationToken);
            if (isFailed) return Result.Fail(errors).WithError("Failed to find [Play ads video] button");

            result = await browser.Click(element, cancellationToken);
            if (result.IsFailed) return result;

            // close if bot click on playing ads
            // chrome will open new tab & pause ads
            // (2026-10-18, Playwright: no window-handle / iframe switching needed any more - the
            // main page stays the active one, the extra tabs are simply closed)
            do
            {
                closeResult = await browser.CloseExtraTabs();
                if (closeResult.IsFailed) return Result.Fail(closeResult.Errors);
                if (closeResult.Value == 0) break;

                (_, isFailed, element, errors) = await browser.GetElement(doc => doc.GetElementbyId("videoFeature"), cancellationToken);
                if (isFailed) return Result.Fail(errors).WithError("Failed to find [Play ads video] button");

                result = await browser.Click(element, cancellationToken);
                if (result.IsFailed) return result;
            }
            while (true);

            result = await browser.WaitPageChanged(TravianUrl.IsDorf, "village overview", cancellationToken);
            if (result.IsFailed) return result;

            await Task.Delay(Random.Shared.Next(5_000, 10_000), CancellationToken.None);

            var dontShowThisAgain = browser.Html.GetElementbyId("dontShowThisAgain");
            if (dontShowThisAgain is not null)
            {
                (_, isFailed, element, errors) = await browser.GetElement(By.XPath(dontShowThisAgain.StableXPath()), cancellationToken);
                if (isFailed) return Result.Fail(errors).WithError("Failed to find [Don't show this again] checkbox");

                result = await browser.Click(element, cancellationToken);
                if (result.IsFailed) return result;

                (_, isFailed, element, errors) = await browser.GetElement(doc => doc.DocumentNode.Descendants("button").FirstOrDefault(x => x.HasClass("dialogButtonOk")), cancellationToken);
                if (isFailed) return Result.Fail(errors).WithError("Failed to find [OK] button");

                result = await browser.Click(element, cancellationToken);
                if (result.IsFailed) return result;
            }

            return Result.Ok();
        }

        private static async Task<Result> Upgrade(
            this IChromeBrowser browser,
            NormalBuildPlan plan,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            var waited = await WaitForButton(browser, plan, logger, doc => UpgradeParser.GetUpgradeButton(doc), cancellationToken, detectQueueFull: true);
            if (waited.IsFailed) return waited;

            var (_, isFailed, element, errors) = await browser.GetElement(doc => UpgradeParser.GetUpgradeButton(doc), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            var result = await browser.Click(element, cancellationToken);
            if (result.IsFailed) return result;

            result = await browser.WaitPageChanged(TravianUrl.IsDorf, "village overview", cancellationToken);
            if (result.IsFailed) return result;

            return Result.Ok();
        }

        private static async Task<Result> Construct(
            this IChromeBrowser browser,
            NormalBuildPlan plan,
            ILogger logger,
            CancellationToken cancellationToken
        )
        {
            var building = plan.Type;
            var waited = await WaitForButton(browser, plan, logger, doc => UpgradeParser.GetConstructButton(doc, building), cancellationToken);
            if (waited.IsFailed) return waited;

            var (_, isFailed, element, errors) = await browser.GetElement(doc => UpgradeParser.GetConstructButton(doc, building), cancellationToken);
            if (isFailed) return Result.Fail(errors);

            var result = await browser.Click(element, cancellationToken);
            if (result.IsFailed) return result;

            result = await browser.WaitPageChanged(TravianUrl.IsDorf, "village overview", cancellationToken);
            if (result.IsFailed) return result;
            return Result.Ok();
        }
    }
}