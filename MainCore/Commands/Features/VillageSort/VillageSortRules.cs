namespace MainCore.Commands.Features.VillageSort
{
    // 2026-12-09, user request: the village list (Villages tab) and the Overview table were always sorted A-Z. Now the order can
    // be chosen: founding order (default), A-Z, Z-A, coordinates, population (biggest first, 2026-12-10).
    //
    // Founding order = the game's village id. Travian numbers villages in the order they were founded (the profile page of the
    // user's account lists 22459, 33411, ..., 51323 with the same order as T-5X-1001 ... 1013 and the game's own `sortIndex`),
    // and the database keeps that id (`Village.Id` = the `data-did` of the village list). Pure (delegates, no entities), so
    // tools/pure-tests can run it.
    public enum VillageSortMode
    {
        Founding = 0,
        NameAscending = 1,
        NameDescending = 2,
        Coordinates = 3,
        Population = 4,
    }

    public static class VillageSortRules
    {
        public const VillageSortMode Default = VillageSortMode.Founding;

        // The combo boxes list the modes in enum order; an unknown index falls back to the default.
        public static VillageSortMode FromIndex(int index)
            => Enum.IsDefined(typeof(VillageSortMode), index) ? (VillageSortMode)index : Default;

        // A tie (same name, same coordinates) is always broken by the id, so the order never flickers between reloads.
        // `population` is only needed for VillageSortMode.Population; a village whose population is unknown (0) comes last.
        public static List<T> Apply<T>(IEnumerable<T> items, VillageSortMode mode, Func<T, int> id, Func<T, string?> name, Func<T, int> x, Func<T, int> y, Func<T, int>? population = null)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            return mode switch
            {
                VillageSortMode.NameAscending => items.OrderBy(i => name(i) ?? "", comparer).ThenBy(id).ToList(),
                VillageSortMode.NameDescending => items.OrderByDescending(i => name(i) ?? "", comparer).ThenBy(id).ToList(),
                VillageSortMode.Coordinates => items.OrderBy(x).ThenBy(y).ThenBy(id).ToList(),
                VillageSortMode.Population => items.OrderByDescending(i => population?.Invoke(i) ?? 0).ThenBy(id).ToList(),
                _ => items.OrderBy(id).ToList(),
            };
        }
    }
}
