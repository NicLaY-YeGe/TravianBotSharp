using MainCore.Commands.Features.SendResource;
using MainCore.UI.Models.Output;
using MainCore.UI.ViewModels.Abstract;
using MainCore.UI.ViewModels.UserControls;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;

namespace MainCore.UI.ViewModels.Tabs
{
    // "Routes" tab: CRUD for TradeRoute rows (execution: TradeRouteTask). Same shape as
    // RaidListViewModel - a form on top, the existing rows in a ListBox (green = active, red =
    // paused), Toggle/Delete act on the selected row.
    [RegisterSingleton<TradeRouteViewModel>]
    public partial class TradeRouteViewModel : AccountTabViewModelBase
    {
        private readonly IDialogService _dialogService;
        private readonly ICustomServiceScopeFactory _serviceScopeFactory;
        private readonly ITaskManager _taskManager;

        public ObservableCollection<WaveAttackVillageItem> Villages { get; } = new();
        public ObservableCollection<WaveAttackVillageItem> TargetVillages { get; } = new();
        public ListBoxItemViewModel Entries { get; } = new();

        [Reactive]
        private WaveAttackVillageItem? _selectedVillage;

        [Reactive]
        private WaveAttackVillageItem? _selectedTargetVillage;

        // true = another player's village, typed as X|Y; false = one of the own villages.
        [Reactive]
        private bool _isForeignTarget;

        [Reactive]
        private string _targetX = "";

        [Reactive]
        private string _targetY = "";

        [Reactive]
        private string _abovePercent = "80";

        [Reactive]
        private bool _sendWood = true;

        [Reactive]
        private bool _sendClay = true;

        [Reactive]
        private bool _sendIron = true;

        [Reactive]
        private bool _sendCrop;

        // Sum of one shipment; empty/0 = no cap (not allowed for foreign targets).
        [Reactive]
        private string _maxPerShipment = "";

        [Reactive]
        private string _intervalMinMinutes = "30";

        [Reactive]
        private string _intervalMaxMinutes = "60";

        public TradeRouteViewModel(IDialogService dialogService, ICustomServiceScopeFactory serviceScopeFactory, ITaskManager taskManager)
        {
            _dialogService = dialogService;
            _serviceScopeFactory = serviceScopeFactory;
            _taskManager = taskManager;

            LoadVillagesCommand.Subscribe(items =>
            {
                var previousSource = SelectedVillage?.VillageId;
                var previousTarget = SelectedTargetVillage?.VillageId;

                Villages.Clear();
                TargetVillages.Clear();
                foreach (var item in items)
                {
                    Villages.Add(item);
                    TargetVillages.Add(item);
                }

                SelectedVillage = Villages.FirstOrDefault(x => x.VillageId == previousSource) ?? Villages.FirstOrDefault();
                SelectedTargetVillage = TargetVillages.FirstOrDefault(x => x.VillageId == previousTarget);
            });

            LoadEntriesCommand.Subscribe(Entries.Load);
        }

        protected override async Task Load(AccountId accountId)
        {
            await LoadVillagesCommand.Execute(accountId);
            await LoadEntriesCommand.Execute(accountId);
        }

        [ReactiveCommand]
        private List<WaveAttackVillageItem> LoadVillages(AccountId accountId)
        {
            using var scope = _serviceScopeFactory.CreateScope(accountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            return context.Villages
                .Where(x => x.AccountId == accountId.Value)
                .ToList()
                .Select(village => new WaveAttackVillageItem(new VillageId(village.Id), village.Name))
                .ToList();
        }

        [ReactiveCommand]
        private List<ListBoxItem> LoadEntries(AccountId accountId)
        {
            using var scope = _serviceScopeFactory.CreateScope(accountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var villageNames = context.Villages
                .Where(x => x.AccountId == accountId.Value)
                .ToDictionary(x => x.Id, x => x.Name);

            string NameOf(int id) => villageNames.TryGetValue(id, out var name) ? name : $"village #{id}";

            return context.TradeRoutes
                .Where(x => x.AccountId == accountId.Value)
                .ToList()
                .Select(route =>
                {
                    var resources = string.Join("/", new[]
                    {
                        route.SendWood ? "wood" : null,
                        route.SendClay ? "clay" : null,
                        route.SendIron ? "iron" : null,
                        route.SendCrop ? "crop" : null,
                    }.Where(x => x is not null));
                    var target = route.IsForeign ? $"({route.TargetX}|{route.TargetY}) [other player]" : NameOf(route.TargetVillageId);
                    var cap = route.MaxPerShipment > 0 ? $" | max {route.MaxPerShipment}/shipment" : "";

                    return new ListBoxItem()
                    {
                        Id = route.Id,
                        Color = route.IsActive ? SplatColor.Green : SplatColor.Red,
                        Content = $"{NameOf(route.VillageId)} -> {target} | {resources} above {route.AbovePercent} %{cap} | every {route.IntervalMinMinutes}-{route.IntervalMaxMinutes}m | next: {route.NextExecuteAt:g}",
                    };
                })
                .ToList();
        }

        [ReactiveCommand]
        private async Task Add()
        {
            if (SelectedVillage is null)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Select a source village."));
                return;
            }

            var targetVillageId = 0;
            var x = 0;
            var y = 0;
            if (IsForeignTarget)
            {
                if (!int.TryParse(TargetX, out x) || !int.TryParse(TargetY, out y))
                {
                    await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Enter valid X/Y target coordinates."));
                    return;
                }
            }
            else
            {
                if (SelectedTargetVillage is null)
                {
                    await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Select a target village (or tick \"Other player's village\" and enter X/Y)."));
                    return;
                }
                if (SelectedTargetVillage.VillageId == SelectedVillage.VillageId)
                {
                    await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Source and target village must differ."));
                    return;
                }
                targetVillageId = SelectedTargetVillage.VillageId.Value;
            }

            if (!int.TryParse(AbovePercent, out var percent) || percent < TradeRouteRules.MinPercent || percent > TradeRouteRules.MaxPercent)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", $"Enter a storage percent between {TradeRouteRules.MinPercent} and {TradeRouteRules.MaxPercent}."));
                return;
            }

            if (!SendWood && !SendClay && !SendIron && !SendCrop)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Tick at least one resource."));
                return;
            }

            long cap = 0;
            if (!string.IsNullOrWhiteSpace(MaxPerShipment) && (!long.TryParse(MaxPerShipment, out cap) || cap < 0))
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Enter a valid per-shipment cap (a number, or leave empty)."));
                return;
            }
            if (IsForeignTarget && cap < MerchantAmountRules.LoadPerMerchant)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", $"A route to another player's village needs a per-shipment cap of at least {MerchantAmountRules.LoadPerMerchant}."));
                return;
            }

            if (!int.TryParse(IntervalMinMinutes, out var intervalMin) || intervalMin < 1)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Enter a valid minimum interval (1 or more minutes)."));
                return;
            }
            if (!int.TryParse(IntervalMaxMinutes, out var intervalMax) || intervalMax < intervalMin)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", "Enter a valid maximum interval (greater than or equal to the minimum)."));
                return;
            }

            var sourceId = SelectedVillage.VillageId;
            var now = DateTime.Now;

            using (var scope = _serviceScopeFactory.CreateScope(AccountId))
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var route = new TradeRoute()
                {
                    AccountId = AccountId.Value,
                    VillageId = sourceId.Value,
                    TargetVillageId = targetVillageId,
                    TargetX = x,
                    TargetY = y,
                    AbovePercent = percent,
                    SendWood = SendWood,
                    SendClay = SendClay,
                    SendIron = SendIron,
                    SendCrop = SendCrop,
                    MaxPerShipment = cap,
                    IntervalMinMinutes = intervalMin,
                    IntervalMaxMinutes = intervalMax,
                    IsActive = true,
                    NextExecuteAt = now,
                };
                context.TradeRoutes.Add(route);
                context.SaveChanges();

                _taskManager.Add(new TradeRouteTask.Task(AccountId, sourceId, new TradeRouteId(route.Id))
                {
                    ExecuteAt = now,
                }, first: true);
            }

            await LoadEntriesCommand.Execute(AccountId);
            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", "Route added and scheduled."));
        }

        [ReactiveCommand]
        private async Task ToggleActive()
        {
            if (Entries.SelectedItem is null)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Warning", "Select a route first."));
                return;
            }

            var routeId = Entries.SelectedItem.Id;

            using (var scope = _serviceScopeFactory.CreateScope(AccountId))
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var route = context.TradeRoutes.FirstOrDefault(x => x.Id == routeId);
                if (route is null) return;

                route.IsActive = !route.IsActive;

                var queued = _taskManager.GetTaskList(AccountId)
                    .OfType<TradeRouteTask.Task>()
                    .FirstOrDefault(t => t.RouteId.Value == routeId);

                if (route.IsActive)
                {
                    if (route.NextExecuteAt < DateTime.Now) route.NextExecuteAt = DateTime.Now;
                    if (queued is null)
                    {
                        _taskManager.Add(new TradeRouteTask.Task(AccountId, new VillageId(route.VillageId), new TradeRouteId(route.Id))
                        {
                            ExecuteAt = route.NextExecuteAt,
                        });
                    }
                }
                else if (queued is not null)
                {
                    _taskManager.Remove(AccountId, queued);
                }

                context.SaveChanges();
            }

            await LoadEntriesCommand.Execute(AccountId);
        }

        [ReactiveCommand]
        private async Task Delete()
        {
            if (Entries.SelectedItem is null)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Warning", "Select a route first."));
                return;
            }

            var routeId = Entries.SelectedItem.Id;

            var confirm = await _dialogService.ConfirmBox.Handle(new MessageBoxData("Warning", "Delete this route?"));
            if (!confirm) return;

            using (var scope = _serviceScopeFactory.CreateScope(AccountId))
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var queued = _taskManager.GetTaskList(AccountId)
                    .OfType<TradeRouteTask.Task>()
                    .FirstOrDefault(t => t.RouteId.Value == routeId);
                if (queued is not null) _taskManager.Remove(AccountId, queued);

                context.TradeRoutes
                    .Where(x => x.Id == routeId)
                    .ExecuteDelete();
            }

            await LoadEntriesCommand.Execute(AccountId);
        }
    }
}
