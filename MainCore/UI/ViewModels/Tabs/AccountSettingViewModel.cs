using MainCore.Commands.Features.NeverAttack;
using MainCore.Commands.UI.Misc;
using MainCore.UI.Models.Input;
using MainCore.UI.Models.Output;
using MainCore.UI.ViewModels.Abstract;
using Microsoft.Extensions.DependencyInjection;
using System.Reactive.Concurrency;
using System.Text.Json;

namespace MainCore.UI.ViewModels.Tabs
{
    [RegisterSingleton<AccountSettingViewModel>]
    public partial class AccountSettingViewModel : AccountTabViewModelBase
    {
        public AccountSettingInput AccountSettingInput { get; } = new();

        private readonly IDialogService _dialogService;
        private readonly IValidator<AccountSettingInput> _accountsettingInputValidator;
        private readonly ICustomServiceScopeFactory _serviceScopeFactory;
        private readonly ITelegramNotifier _telegramNotifier;
        private readonly INeverAttackStore _neverAttackStore;
        private readonly IOasisCoordinateStore _oasisCoordinateStore;

        // 2026-12-18: coordinates that must never be attacked, one per line (see NeverAttackRules).
        [Reactive]
        private string _neverAttackText = "";

        // 2026-12-18: oasis coordinates typed by hand, extra candidates for Oasis scout.
        [Reactive]
        private string _oasisListText = "";

        [Reactive]
        private string _telegramBotToken = "";

        [Reactive]
        private string _telegramChatId = "";

        [Reactive]
        private bool _telegramNotifyOnAttack = true;

        [Reactive]
        private bool _telegramNotifyOnPause = true;

        public AccountSettingViewModel(IDialogService dialogService, IValidator<AccountSettingInput> accountsettingInputValidator, ICustomServiceScopeFactory serviceScopeFactory, ITelegramNotifier telegramNotifier, INeverAttackStore neverAttackStore, IOasisCoordinateStore oasisCoordinateStore)
        {
            _dialogService = dialogService;
            _accountsettingInputValidator = accountsettingInputValidator;
            _serviceScopeFactory = serviceScopeFactory;
            _telegramNotifier = telegramNotifier;
            _neverAttackStore = neverAttackStore;
            _oasisCoordinateStore = oasisCoordinateStore;

            LoadSettingsCommand.Subscribe(AccountSettingInput.Set);
        }

        protected override async Task Load(AccountId accountId)
        {
            await LoadSettingsCommand.Execute(accountId);

            var telegramSetting = _telegramNotifier.Get(accountId);
            var neverAttackText = _neverAttackStore.GetText(accountId);
            var oasisListText = _oasisCoordinateStore.GetText(accountId);

            // 2026-10-22: Load runs on the task pool (AccountTabViewModelBase/TabViewModelBase use
            // ObserveOn(RxApp.TaskpoolScheduler)), and the view two-way binds these properties
            // (AccountSettingTab.xaml.cs), so setting them here read the control's ViewModel from a
            // non-UI thread: "The calling thread cannot access this object because a different thread
            // owns it" (live log 10:35:59). Set them on the UI thread.
            RxApp.MainThreadScheduler.Schedule(() =>
            {
                NeverAttackText = neverAttackText;
                OasisListText = oasisListText;
                TelegramBotToken = telegramSetting.BotToken;
                TelegramChatId = telegramSetting.ChatId;
                TelegramNotifyOnAttack = telegramSetting.NotifyOnAttack;
                TelegramNotifyOnPause = telegramSetting.NotifyOnPause;
            });
        }

        [ReactiveCommand]
        private async Task TestTelegram()
        {
            _telegramNotifier.Save(AccountId, new TelegramAccountSetting
            {
                BotToken = TelegramBotToken,
                ChatId = TelegramChatId,
                NotifyOnAttack = TelegramNotifyOnAttack,
                NotifyOnPause = TelegramNotifyOnPause,
            });

            await _telegramNotifier.NotifyAsync(AccountId, "\u2705 TravianBotSharp test message.");
            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", "Test message sent (check your Telegram chat)."));
        }

        [ReactiveCommand]
        private async Task Save()
        {
            var oasisList = NeverAttackRules.Parse(OasisListText);
            if (oasisList.InvalidLines.Count > 0)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error",
                    "Oasis list: these lines are not coordinates (use x|y, one per line), nothing was saved:\n" + string.Join("\n", oasisList.InvalidLines)));
                return;
            }

            var neverAttack = NeverAttackRules.Parse(NeverAttackText);
            if (neverAttack.InvalidLines.Count > 0)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error",
                    "Never-attack list: these lines are not coordinates (use x|y, one per line), nothing was saved:\n" + string.Join("\n", neverAttack.InvalidLines)));
                return;
            }

            var result = await _accountsettingInputValidator.ValidateAsync(AccountSettingInput);
            if (!result.IsValid)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", result.ToString()));
                return;
            }

            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var saveAccountSettingCommand = scope.ServiceProvider.GetRequiredService<SaveAccountSettingCommand.Handler>();
            await saveAccountSettingCommand.HandleAsync(new(AccountId, AccountSettingInput.Get()));

            _neverAttackStore.SaveText(AccountId, NeverAttackText);
            _oasisCoordinateStore.SaveText(AccountId, OasisListText);

            _telegramNotifier.Save(AccountId, new TelegramAccountSetting
            {
                BotToken = TelegramBotToken,
                ChatId = TelegramChatId,
                NotifyOnAttack = TelegramNotifyOnAttack,
                NotifyOnPause = TelegramNotifyOnPause,
            });

            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", $"Settings saved. Never-attack list: {neverAttack.List.Count} coordinate(s)."));
        }

        [ReactiveCommand]
        private async Task Import()
        {
            var path = await _dialogService.OpenFileDialog.Handle(Unit.Default);
            Dictionary<AccountSettingEnums, int> settings;
            try
            {
                var jsonString = await File.ReadAllTextAsync(path);
                settings = JsonSerializer.Deserialize<Dictionary<AccountSettingEnums, int>>(jsonString)!;
            }
            catch
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Warning", "Invalid file."));
                return;
            }

            AccountSettingInput.Set(settings);
            var result = await _accountsettingInputValidator.ValidateAsync(AccountSettingInput);
            if (!result.IsValid)
            {
                await _dialogService.MessageBox.Handle(new MessageBoxData("Error", result.ToString()));
                return;
            }

            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var saveAccountSettingCommand = scope.ServiceProvider.GetRequiredService<SaveAccountSettingCommand.Handler>();
            await saveAccountSettingCommand.HandleAsync(new(AccountId, AccountSettingInput.Get()));

            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", "Settings imported."));
        }

        [ReactiveCommand]
        private async Task Export()
        {
            var path = await _dialogService.SaveFileDialog.Handle(Unit.Default);
            if (string.IsNullOrEmpty(path)) return;

            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = context.AccountsSetting
              .Where(x => x.AccountId == AccountId.Value)
              .ToDictionary(x => x.Setting, x => x.Value);

            var jsonString = JsonSerializer.Serialize(settings);
            await File.WriteAllTextAsync(path, jsonString);
            await _dialogService.MessageBox.Handle(new MessageBoxData("Information", "Settings exported."));
        }

        [ReactiveCommand]
        private Dictionary<AccountSettingEnums, int> LoadSettings(AccountId accountId)
        {
            using var scope = _serviceScopeFactory.CreateScope(AccountId);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = context.AccountsSetting
              .Where(x => x.AccountId == AccountId.Value)
              .ToDictionary(x => x.Setting, x => x.Value);
            return settings;
        }
    }
}