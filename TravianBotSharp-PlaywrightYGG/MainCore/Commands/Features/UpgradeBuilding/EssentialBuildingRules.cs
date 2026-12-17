namespace MainCore.Commands.Features.UpgradeBuilding
{
    // 2026-11-04 (user request, after a village was razed by catapults): without a Main Building nothing else can be
    // constructed in the village, and without a Warehouse / Granary nothing can be stored. If an attack destroys one of
    // these while nobody is watching, the whole build list is stuck. This rule says which of the three the village is
    // MISSING and where to rebuild it; the jobs are queued at the top of the build list up to level 3.
    //
    // "Missing" = no entry of that type in the village layout. The layout passed in is the merged one of
    // GetLayoutBuildingsCommand (built + under construction + queued as a job), so a rebuild that is already queued is
    // never queued twice. Pure (no browser, no database), unit tested.
    public sealed record EssentialPlan(BuildingEnums Type, int Location, int Level);

    public static class EssentialBuildingRules
    {
        // Rebuilt to this level ("at least level 3", user decision).
        public const int TargetLevel = 3;

        // The Main Building always stands on slot 26, the Rally Point on 39, the Wall on 40.
        public const int MainBuildingLocation = 26;
        public const int RallyPointLocation = 39;
        public const int WallLocation = 40;

        // Infrastructure slots are 19..40. A layout that holds fewer entries than this has not been read from the village
        // page yet (new village, parse glitch): then nothing is "missing" - it is simply unknown.
        public const int FirstInfrastructureLocation = 19;
        public const int MinScannedInfrastructure = 18;

        public static bool IsLayoutScanned(IReadOnlyCollection<BuildingItem> buildings)
        {
            return buildings.Count(x => x.Location >= FirstInfrastructureLocation) >= MinScannedInfrastructure;
        }

        // Rebuilt jobs are put on top of the build list one after the other, so the LAST one queued ends up FIRST. User order
        // (2026-12-17): Main Building -> Granary -> Warehouse -> Rally Point, so the plans are returned in the reverse of that:
        // Rally Point, Warehouse, Granary, Main Building.
        // 2026-12-16 (user request): the Rally Point is essential too - without it Dodge, Oasis scout, Park troops and every
        // troop send are impossible, and nobody may be watching when it is destroyed. It stands on slot 39.
        public static List<EssentialPlan> Plan(IReadOnlyCollection<BuildingItem> buildings)
        {
            var plans = new List<EssentialPlan>();
            if (!IsLayoutScanned(buildings)) return plans;

            if (!buildings.Any(x => x.Type == BuildingEnums.RallyPoint))
            {
                var rally = buildings.FirstOrDefault(x => x.Location == RallyPointLocation);
                if (rally is not null && rally.Type == BuildingEnums.Site)
                {
                    plans.Add(new EssentialPlan(BuildingEnums.RallyPoint, RallyPointLocation, TargetLevel));
                }
            }

            // Free slots are handed out Granary first (lower slot), but queued Warehouse first (see above).
            var taken = new HashSet<int>();
            var storage = new Dictionary<BuildingEnums, EssentialPlan>();
            foreach (var type in new[] { BuildingEnums.Granary, BuildingEnums.Warehouse })
            {
                if (buildings.Any(x => x.Type == type)) continue;

                var site = buildings
                    .Where(x => x.Type == BuildingEnums.Site)
                    .Where(x => x.Location >= FirstInfrastructureLocation && x.Location < WallLocation)
                    .Where(x => x.Location != MainBuildingLocation && x.Location != RallyPointLocation)
                    .Where(x => !taken.Contains(x.Location))
                    .OrderBy(x => x.Location)
                    .FirstOrDefault();
                if (site is null) continue;

                taken.Add(site.Location);
                storage[type] = new EssentialPlan(type, site.Location, TargetLevel);
            }
            if (storage.TryGetValue(BuildingEnums.Warehouse, out var warehousePlan)) plans.Add(warehousePlan);
            if (storage.TryGetValue(BuildingEnums.Granary, out var granaryPlan)) plans.Add(granaryPlan);

            if (!buildings.Any(x => x.Type == BuildingEnums.MainBuilding))
            {
                var slot = buildings.FirstOrDefault(x => x.Location == MainBuildingLocation);
                if (slot is not null && slot.Type == BuildingEnums.Site)
                {
                    plans.Add(new EssentialPlan(BuildingEnums.MainBuilding, MainBuildingLocation, TargetLevel));
                }
            }

            return plans;
        }

        // 2026-12-17 (user decision): the order of these four must never change. The flexible build order (build something
        // else when the first job waits for resources) therefore leaves a first job that is one of them alone.
        public static bool IsEssential(BuildingEnums type, int level)
        {
            return level <= TargetLevel
                && type is BuildingEnums.MainBuilding or BuildingEnums.Granary or BuildingEnums.Warehouse or BuildingEnums.RallyPoint;
        }

        // The first Main Building level takes very long to build (no Main Building = the slow base build time), so it is
        // finished with gold at once (user decision 2026-12-17). `level` is the level shown in the construction queue.
        public static bool IsMainBuildingFirstLevel(BuildingEnums type, int level)
        {
            return type == BuildingEnums.MainBuilding && level <= 1;
        }
    }
}
