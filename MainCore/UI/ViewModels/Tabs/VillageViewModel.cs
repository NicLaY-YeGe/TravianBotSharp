using MainCore.Commands.Features.VillageSort;
using MainCore.UI.Models.Output;
using MainCore.UI.Stores;
using MainCore.UI.ViewModels.Abstract;
using MainCore.UI.ViewModels.UserControls;
using Microsoft.Extensions.DependencyInjection;

namespace MainCore.UI.ViewModels.Tabs
{
    [RegisterSingleton<VillageViewModel>]
    public partial class VillageViewModel : AccountTabViewModelBase
    {
        private readonly VillageTabStore _villageTabStore;

        private readonly IDialogService _dialogService;
        private readonly ICustomServiceScopeFactory _serviceScopeFactory;
        private readonly ITaskManager _taskManager;
        public ListBoxItemViewModel Villages { get; } = new();

        public VillageTabStore VillageTabStore => _villageTabStore;

        private readonly VillageSortStore _sortStore;
        public VillageSortStore SortStore => _sortStore;

        public VillageViewModel(VillageTabStore villageTabStore, IDialogService dialogService, ICustomServiceScopeFactory serviceScopeFactory, IRxQueue rxQueue, ITaskManager taskManager, VillageSortStore sortStore)
        {
            _sortStore = sortStore;
            _villageTabStore = villageTabStore;
            _dialogService = dialogService;
            _serviceScopeFactory = serviceScopeFactory;
            _taskManager = taskManager;

            var villageObservable = this.WhenAnyValue(x => x.Villages.SelectedItem);
            villageObservable.BindTo(_selectedItemStore, vm => vm.Village);
            villageObservable.Subscribe(x =>
            {
                var tabType = VillageTabType.Normal;
                if (x is null) tabType = VillageTabType.NoVillage;
                _villageTabStore.SetTabType(tabType);
            });

            LoadVillageCommand.Subscribe(Villages.Load);

            // 2026-12-09: another sort order was picked (here or on the Overview tab) -> rebuild the list
            this.WhenAnyValue(x => x.SortStore.SelectedIndex)
                .Skip(1)
                .Where(_ => IsActive && AccountId != AccountId.Empty)
                .Do(_ => RequestPopulationRead())
                .Select(_ => AccountId)
                .ObserveOn(RxApp.TaskpoolScheduler)
                .InvokeCommand(LoadVillageCommand);

            rxQueue.GetObservable<VillagesModified>()
                .InvokeCommand(VillagesModifiedCommand);

            VillagesModifiedCommand
                .Where(x => x)
                .Select(_ => AccountId)
                .Throttle(TimeSpan.FromMilliseconds(1000), RxApp.TaskpoolScheduler)
                .ObserveOn(RxApp.TaskpoolScheduler)
                .InvokeCommand(LoadVillageCommand);
        }

        // 2026-12-10: "Sort: population" needs the numbers; when they are missing or older than 3 h and the account is online,
        // the one-page read is queued at the front (a failed read only leaves the old numbers).
        private void RequestPopulationRead()
        {
            if (_sortStore.Mode != VillageSortMode.Population) return;
            if (!VillagePopulationStore.NeedsRead(DateTime.Now)) return;
            if (_taskManager.GetStatus(AccountId) != StatusEnums.Online) return;
            if (_taskManager.IsExist<ReadVillagePopulationTask.Task>(AccountId)) return;
            _taskManager.Add(new ReadVillagePopulationTask.Task(AccountId), first: true);
        }

        [ReactiveCommand]
        public bool VillagesModified(VillagesModified notification)
        {
            if (!IsActive) return false;
            if (notification.AccountId != AccountId) return false;
            return true;
        }

        protected override async Task Load(AccountId accountId)
        {
            await LoadVillageCommand.Execute(accountId);
        }

        [ReactiveCommand]
        private async Task LoadCurrent()
        {
            if (Villages.SelectedItem is null)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Warning", "No village selected"));
                return;
            }

            var villageId = new VillageId(Villages.SelectedItem.Id);
            _taskManager.AddOrUpdate<UpdateBuildingTask.Task>(new(AccountId, villageId));

            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", $"Added update task"));
        }

        [ReactiveCommand]
        private async Task LoadUnload()
        {
            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var missingBuildingVillagesSpec = new MissingBuildingVillagesSpec(AccountId);

            var villages = context.Villages
                .WithSpecification(missingBuildingVillagesSpec)
                .ToList();

            foreach (var village in villages)
            {
                _taskManager.AddOrUpdate<UpdateBuildingTask.Task>(new(AccountId, village));
            }

            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", $"Added update task"));
        }

        [ReactiveCommand]
        private async Task LoadAll()
        {
            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var villagesSpec = new VillagesSpec(AccountId);
            var villages = context.Villages
                .WithSpecification(villagesSpec)
                .ToList();
            foreach (var village in villages)
            {
                _taskManager.AddOrUpdate<UpdateBuildingTask.Task>(new(AccountId, village));
            }
            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", $"Added update task"));
        }

        [ReactiveCommand]
        private List<ListBoxItem> LoadVillage(AccountId accountId)
        {
            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var villages = context.Villages
                .Where(x => x.AccountId == accountId.Value)
                .Select(x => new { x.Id, x.Name, x.X, x.Y })
                .ToList();
            // 2026-12-09: order chosen in the combo box (default: founding order = village id)
            var items = VillageSortRules.Apply(villages, _sortStore.Mode, x => x.Id, x => x.Name, x => x.X, x => x.Y, x => VillagePopulationStore.Get(x.Id))
                .Select(x => new ListBoxItem()
                {
                    Id = x.Id,
                    Content = VillagePopulationStore.Has(x.Id)
                        ? $"{x.Name}{Environment.NewLine}({x.X}|{x.Y})  pop {VillagePopulationStore.Get(x.Id)}"
                        : $"{x.Name}{Environment.NewLine}({x.X}|{x.Y})",
                })
                .ToList();
            return items;
        }
    }
}