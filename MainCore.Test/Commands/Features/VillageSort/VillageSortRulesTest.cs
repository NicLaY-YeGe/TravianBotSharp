using MainCore.Commands.Features.VillageSort;

namespace MainCore.Test.Commands.Features.VillageSort
{
    public class VillageSortRulesTest
    {
        private sealed record V(int Id, string Name, int X, int Y);

        // Ids in founding order, names deliberately NOT in that order.
        private static readonly V[] Villages =
        [
            new(50674, "Bravo", -42, 37),
            new(22459, "Charlie", -43, 34),
            new(33411, "alpha", -47, 36),
            new(40689, "Delta", -44, 34),
        ];

        private static List<int> Ids(VillageSortMode mode)
            => VillageSortRules.Apply(Villages, mode, v => v.Id, v => v.Name, v => v.X, v => v.Y).Select(v => v.Id).ToList();

        [Fact]
        public void Founding_OrdersByIdAscending()
            => Ids(VillageSortMode.Founding).ShouldBe([22459, 33411, 40689, 50674]);

        [Fact]
        public void NameAscending_IgnoresCase()
            => Ids(VillageSortMode.NameAscending).ShouldBe([33411, 50674, 22459, 40689]);

        [Fact]
        public void NameDescending_IsTheReverse()
            => Ids(VillageSortMode.NameDescending).ShouldBe([40689, 22459, 50674, 33411]);

        [Fact]
        public void Coordinates_OrderByXThenY()
            => Ids(VillageSortMode.Coordinates).ShouldBe([33411, 40689, 22459, 50674]);

        [Fact]
        public void Population_BiggestFirst_UnknownLast_TiesById()
        {
            var population = new Dictionary<int, int> { [22459] = 991, [33411] = 769, [40689] = 769 };
            VillageSortRules.Apply(Villages, VillageSortMode.Population, v => v.Id, v => v.Name, v => v.X, v => v.Y, v => population.GetValueOrDefault(v.Id))
                .Select(v => v.Id).ShouldBe([22459, 33411, 40689, 50674]);
        }

        [Fact]
        public void Population_WithoutNumbers_FallsBackToFoundingOrder()
            => Ids(VillageSortMode.Population).ShouldBe([22459, 33411, 40689, 50674]);

        [Fact]
        public void SameName_IsBrokenByTheId()
        {
            var same = new[] { new V(3, "x", 0, 0), new V(1, "x", 0, 0), new V(2, "x", 0, 0) };
            VillageSortRules.Apply(same, VillageSortMode.NameAscending, v => v.Id, v => v.Name, v => v.X, v => v.Y)
                .Select(v => v.Id).ShouldBe([1, 2, 3]);
        }

        [Fact]
        public void FromIndex_FallsBackToTheDefault()
        {
            VillageSortRules.FromIndex(0).ShouldBe(VillageSortMode.Founding);
            VillageSortRules.FromIndex(3).ShouldBe(VillageSortMode.Coordinates);
            VillageSortRules.FromIndex(4).ShouldBe(VillageSortMode.Population);
            VillageSortRules.FromIndex(-1).ShouldBe(VillageSortRules.Default);
            VillageSortRules.FromIndex(99).ShouldBe(VillageSortRules.Default);
        }
    }
}
