using System.Text.Json;
using MainCore.Commands.Features.UpgradeBuilding;

namespace MainCore.Commands.UI.Villages.BuildViewModel
{
    [Handler]
    public static partial class FixJobsCommand
    {
        public sealed record Command(VillageId VillageId, List<JobDto> Jobs, bool Shuffle) : IVillageCommand;

        private static async ValueTask<List<JobDto>> HandleAsync(
            Command command,
            GetLayoutBuildingsCommand.Handler getLayoutBuildingsQuery,
            ILogger logger
            )
        {
            var (villageId, jobs, shuffle) = command;
            var buildings = await getLayoutBuildingsQuery.HandleAsync(new(villageId));

            // 2026-11-19: resource-field plans are paired with this village's fields by TYPE and ordinal instead of being
            // dropped when the slot of the list holds another resource (see ResourceFieldMapRules).
            var fieldMap = BuildFieldMap(buildings, jobs);
            LogFieldMap(logger, villageId, fieldMap);

            var dropped = new List<(string Job, string Reason)>();
            var relocated = new List<string>();
            var layoutSummary = DescribeLayout(buildings);
            var reservedLocations = GetReservedLocations(jobs);
            var modifiedJobs = GetModifiedJobs(buildings, jobs, shuffle, fieldMap, dropped, reservedLocations, relocated).ToList();

            // 2026-12-07: a job whose slot is taken by another building (e.g. the template's Town Hall at 21 while its own
            // Sawmill also sits at 21) moves to a free slot no other job of the list wants, instead of being left out.
            if (relocated.Count > 0)
            {
                logger.Information(
                    "Build list for village {VillageId}: the slot of {Count} job(s) was taken by another building, moved to a free slot: {Details}",
                    villageId, relocated.Count, string.Join("; ", relocated));
            }

            // 2026-11-20 diagnostics: a template applied to a new village once matched only the resource-field jobs (38/66) and the
            // cause could not be found from the logs. Say WHY every job was left out, together with what the layout looked like.
            if (dropped.Count > 0)
            {
                logger.Warning(
                    "Build list for village {VillageId}: {Dropped} of {Total} jobs were left out. Layout seen: {Layout}. Left out: {Details}",
                    villageId, dropped.Count, jobs.Count, layoutSummary,
                    string.Join("; ", dropped.Select(x => $"{x.Job} ({x.Reason})")));
            }
            return modifiedJobs;
        }

        // Rows the layout has, e.g. "42 rows: 18 fields, 24 centre plots (22 empty); centre plots found: 19-40".
        private static string DescribeLayout(List<BuildingItem> buildings)
        {
            var fields = buildings.Count(x => x.Location <= 18);
            var centre = buildings.Where(x => x.Location > 18).ToList();
            var empty = centre.Count(x => x.Type == BuildingEnums.Site);
            var centreRange = centre.Count == 0 ? "none" : $"{centre.Min(x => x.Location)}-{centre.Max(x => x.Location)}";
            var known = string.Join(",", centre.Where(x => x.Type != BuildingEnums.Site).OrderBy(x => x.Location).Select(x => $"{x.Location}:{x.Type}{x.Level}"));
            return $"{buildings.Count} rows: {fields} field rows, {centre.Count} centre rows ({empty} empty), centre locations {centreRange}, built: [{known}]";
        }

        private static string DropReason(List<BuildingItem> buildings, NormalBuildPlan plan)
        {
            var building = buildings.Find(x => x.Location == plan.Location);
            if (building is null) return $"no building row for location {plan.Location}";
            if (building.Type != BuildingEnums.Site && building.Type != plan.Type) return $"location {plan.Location} holds {building.Type}";
            if (building.Type != BuildingEnums.Site && building.Level >= plan.Level) return $"already level {building.Level}";
            return "not valid";
        }

        private static Dictionary<(int Type, int Location), int> BuildFieldMap(List<BuildingItem> buildings, List<JobDto> jobs)
        {
            var listUses = new List<(int Type, int Location)>();
            foreach (var job in jobs)
            {
                if (job.Type != JobTypeEnums.NormalBuild) continue;
                NormalBuildPlan? plan;
                try
                {
                    plan = JsonSerializer.Deserialize<NormalBuildPlan>(job.Content);
                }
                catch (JsonException)
                {
                    continue;
                }
                if (plan is null || !plan.Type.IsResourceField()) continue;
                listUses.Add(((int)plan.Type, plan.Location));
            }

            var villageFields = buildings
                .Where(x => x.Type.IsResourceField())
                .Select(x => (x.Location, (int)x.Type));
            return ResourceFieldMapRules.Build(listUses, villageFields);
        }

        private static void LogFieldMap(ILogger logger, VillageId villageId, Dictionary<(int Type, int Location), int> fieldMap)
        {
            var moved = fieldMap.Where(x => x.Value != ResourceFieldMapRules.NoField && x.Value != x.Key.Location).ToList();
            if (moved.Count > 0)
            {
                logger.Information(
                    "Build list for village {VillageId}: resource fields of the list were paired with this village's fields by type ({Pairs}).",
                    villageId, string.Join(", ", moved.OrderBy(x => x.Key.Type).ThenBy(x => x.Key.Location).Select(x => $"{(BuildingEnums)x.Key.Type} {x.Key.Location} -> {x.Value}")));
            }

            var dropped = fieldMap.Where(x => x.Value == ResourceFieldMapRules.NoField).ToList();
            if (dropped.Count > 0)
            {
                logger.Warning(
                    "Build list for village {VillageId}: the village has fewer fields of some types than the list uses - jobs for {Fields} were left out.",
                    villageId, string.Join(", ", dropped.OrderBy(x => x.Key.Type).ThenBy(x => x.Key.Location).Select(x => $"{(BuildingEnums)x.Key.Type} (list location {x.Key.Location})")));
            }
        }

        private static readonly List<int> _excludedLocations = new() { 26, 39, 40 }; //main building, rallypoint and wall

        private static readonly Dictionary<ResourcePlanEnums, List<BuildingEnums>> _fieldList = new()
        {
            {ResourcePlanEnums.AllResources, new(){
                BuildingEnums.Woodcutter,
                BuildingEnums.ClayPit,
                BuildingEnums.IronMine,
                BuildingEnums.Cropland,}},
            {ResourcePlanEnums.ExcludeCrop, new() {
                BuildingEnums.Woodcutter,
                BuildingEnums.ClayPit,
                BuildingEnums.IronMine,}},
            {ResourcePlanEnums.OnlyCrop, new() {
                BuildingEnums.Cropland,}},
        };

        // Slots (centre, not fields) that some job of the list asks for - a relocated job must not take one of them.
        private static HashSet<int> GetReservedLocations(List<JobDto> jobs)
        {
            var reserved = new HashSet<int>();
            foreach (var job in jobs)
            {
                if (job.Type != JobTypeEnums.NormalBuild) continue;
                try
                {
                    var plan = JsonSerializer.Deserialize<NormalBuildPlan>(job.Content);
                    if (plan is not null && !plan.Type.IsResourceField()) reserved.Add(plan.Location);
                }
                catch (JsonException)
                {
                }
            }
            return reserved;
        }

        private static IEnumerable<JobDto> GetModifiedJobs(List<BuildingItem> buildings, List<JobDto> jobs, bool shuffle, Dictionary<(int Type, int Location), int> fieldMap, List<(string Job, string Reason)> dropped, HashSet<int> reservedLocations, List<string> relocated)
        {
            var changedLocations = new Dictionary<int, int>();
            foreach (var job in jobs)
            {
                switch (job.Type)
                {
                    case JobTypeEnums.NormalBuild:
                        {
                            var plan = JsonSerializer.Deserialize<NormalBuildPlan>(job.Content)!;

                            if (plan.Type.IsResourceField())
                            {
                                // -1 (no counterpart) finds no building in IsValidPlan, so the job is left out.
                                plan.Location = ResourceFieldMapRules.Resolve(fieldMap, (int)plan.Type, plan.Location);
                            }
                            else
                            {
                                var before = plan.Location;
                                Modify(buildings, plan, changedLocations, shuffle, reservedLocations);
                                if (!shuffle && plan.Location != before && !plan.Type.IsMultipleBuilding() && IsSlotConflictMove(buildings, plan, before))
                                {
                                    relocated.Add($"{plan.Type} to {plan.Level}: {before} -> {plan.Location}");
                                }
                            }
                            job.Content = GetContent(plan);

                            var reason = plan.Location == ResourceFieldMapRules.NoField && plan.Type.IsResourceField()
                                ? "the village has no field of this type left to pair with"
                                : DropReason(buildings, plan);
                            if (IsValidPlan(buildings, plan)) yield return job;
                            else dropped.Add(($"{plan.Type} to {plan.Level}", reason));
                            continue;
                        }
                    case JobTypeEnums.ResourceBuild:
                        {
                            var plan = JsonSerializer.Deserialize<ResourceBuildPlan>(job.Content)!;
                            if (IsValidPlan(buildings, plan)) yield return job;
                            else dropped.Add(($"resource fields ({plan.Plan}) to {plan.Level}", "all of those fields are already at that level"));
                            continue;
                        }
                    default:
                        continue;
                }
            }
        }

        private static string GetContent(NormalBuildPlan plan)
        {
            return JsonSerializer.Serialize(plan);
        }

        private static bool IsValidPlan(List<BuildingItem> buildings, ResourceBuildPlan plan)
        {
            var fieldTypes = _fieldList[plan.Plan];

            var fields = buildings
                .Where(x => fieldTypes.Contains(x.Type))
                .ToList();

            if (fields.TrueForAll(x => x.Level >= plan.Level)) return false;

            foreach (var field in fields)
            {
                if (field.Level < plan.Level) field.JobLevel = plan.Level;
            }
            return true;
        }

        private static bool IsValidPlan(List<BuildingItem> buildings, NormalBuildPlan plan)
        {
            var building = buildings.Find(x => x.Location == plan.Location);
            if (building is null) return false;

            if (building.Type != BuildingEnums.Site)
            {
                if (building.Type != plan.Type) return false;
                if (building.Level >= plan.Level) return false;
            }
            else
            {
                building.Type = plan.Type;
            }

            building.JobLevel = plan.Level;
            return true;
        }

        // True when the plan ended up on a free slot after its own slot was found taken (not a "same type elsewhere" move).
        private static bool IsSlotConflictMove(List<BuildingItem> buildings, NormalBuildPlan plan, int before)
        {
            var oldSlot = buildings.Find(x => x.Location == before);
            var newSlot = buildings.Find(x => x.Location == plan.Location);
            return oldSlot is not null && oldSlot.Type != BuildingEnums.Site && oldSlot.Type != plan.Type
                && newSlot is not null && newSlot.Type == BuildingEnums.Site;
        }

        private static void Modify(List<BuildingItem> buildings, NormalBuildPlan plan, Dictionary<int, int> changedLocations, bool shuffle, HashSet<int> reservedLocations)
        {
            if (plan.Type.IsResourceField()) return;

            if (plan.Type.IsMultipleBuilding())
            {
                if (ModifyMultiple(buildings, plan)) return;
            }
            else
            {
                if (plan.Type.IsWall())
                {
                    // Location 40 should always be scanned before this runs (see
                    // ApplyBuildTemplateTask.CanStart), but fall back to the plan's own type
                    // rather than crash if it isn't there yet.
                    var wall = buildings.Find(x => x.Location == 40);
                    if (wall is not null && plan.Type != wall.Type)
                    {
                        plan.Type = wall.Type;
                    }
                }

                if (ModifySame(buildings, plan)) return;
            }

            if (_excludedLocations.Contains(plan.Location)) return;

            if (!shuffle && ModifyConflict(buildings, plan, reservedLocations)) return;

            if (shuffle)
            {
                ModifyRandom(buildings, plan, changedLocations);
            }
        }

        // 2026-12-07 (live log 2026-12-05, new village: "TownHall to 1 (location 21 holds Sawmill)"): the plan's slot holds a
        // different building (including one an earlier job of the same list just claimed) - take the lowest free centre
        // slot that no job of the list asks for. No such slot = the job is left out as before.
        private static bool ModifyConflict(List<BuildingItem> buildings, NormalBuildPlan plan, HashSet<int> reservedLocations)
        {
            var atSlot = buildings.Find(x => x.Location == plan.Location);
            if (atSlot is null || atSlot.Type == BuildingEnums.Site || atSlot.Type == plan.Type) return false;

            var free = buildings
                .Where(x => x.Type == BuildingEnums.Site && x.Location > 18)
                .Where(x => !_excludedLocations.Contains(x.Location) && !reservedLocations.Contains(x.Location))
                .OrderBy(x => x.Location)
                .FirstOrDefault();
            if (free is null) return false;

            plan.Location = free.Location;
            return true;
        }

        private static bool ModifyMultiple(List<BuildingItem> buildings, NormalBuildPlan plan)
        {
            var largestLevelBuilding = buildings
                .Where(x => x.Type == plan.Type)
                .OrderByDescending(x => x.Level)
                .FirstOrDefault();
            if (largestLevelBuilding is not null && largestLevelBuilding.Type.GetMaxLevel() > largestLevelBuilding.Level)
            {
                plan.Location = largestLevelBuilding.Location;
                return true;
            }
            return false;
        }

        private static bool ModifySame(List<BuildingItem> buildings, NormalBuildPlan plan)
        {
            var sameTypeBuilding = buildings
                .Find(x => x.Type == plan.Type);
            if (sameTypeBuilding is not null)
            {
                if (sameTypeBuilding.Location != plan.Location)
                {
                    plan.Location = sameTypeBuilding.Location;
                }
                return true;
            }
            return false;
        }

        private static void ModifyRandom(List<BuildingItem> buildings, NormalBuildPlan plan, Dictionary<int, int> changedLocations)
        {
            var freeLocations = buildings
              .Where(x => x.Type == BuildingEnums.Site)
              .Select(x => x.Location)
              .Where(x => !_excludedLocations.Contains(x))
              .ToList();

            if (freeLocations.Count == 0)
            {
                plan.Location = -1;
            }
            else
            {
                if (!changedLocations.TryGetValue(plan.Location, out int value))
                {
                    value = GetRandomLocation(freeLocations);
                    changedLocations[plan.Location] = value;
                }

                plan.Location = value;
            }
        }

        private static int GetRandomLocation(List<int> freeLocations)
        {
            return freeLocations[Random.Shared.Next(0, freeLocations.Count - 1)];
        }
    }
}