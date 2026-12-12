using MainCore.Commands.Features.VillageSort;
using MainCore.UI.ViewModels.Abstract;

namespace MainCore.UI.Stores
{
    // 2026-12-09: the order of the village list (Villages tab) and of the Overview table - one choice for both, kept in
    // memory (the default, founding order, is what every start gives). The combo boxes of both tabs bind SelectedIndex
    // (0 founding, 1 A-Z, 2 Z-A, 3 coordinates = VillageSortMode).
    [RegisterSingleton<VillageSortStore>]
    public partial class VillageSortStore : ViewModelBase
    {
        [Reactive]
        private int _selectedIndex = (int)VillageSortRules.Default;

        public VillageSortMode Mode => VillageSortRules.FromIndex(SelectedIndex);
    }
}
