using System.Text.Json;
using MainCore.Commands.Features.NeverAttack;

namespace MainCore.Services
{
    public interface INeverAttackStore
    {
        // The text exactly as the user typed it (shown back in the Account setting tab).
        string GetText(AccountId accountId);

        void SaveText(AccountId accountId, string text);

        // True when (x|y) is on this account's never-attack list.
        bool IsBlocked(AccountId accountId, int x, int y);
    }

    // 2026-12-18: kept in its own JSON file next to TBS.db, like TelegramNotifier, because the
    // AccountSetting table only stores ints and a coordinate list needs no DB schema change.
    // The parsed list is cached per account and rebuilt only when the text is saved.
    [RegisterSingleton<INeverAttackStore, NeverAttackStore>]
    public sealed class NeverAttackStore : INeverAttackStore
    {
        private readonly ILogger _logger;
        private readonly string _filePath = Path.Combine(AppContext.BaseDirectory, "never-attack.json");
        private readonly object _lock = new();
        private Dictionary<int, string>? _texts;
        private readonly Dictionary<int, NeverAttackList> _parsed = [];

        public NeverAttackStore(ILogger logger)
        {
            _logger = logger.ForContext<NeverAttackStore>();
        }

        public string GetText(AccountId accountId)
        {
            lock (_lock)
            {
                return Load().TryGetValue(accountId.Value, out var text) ? text : "";
            }
        }

        public void SaveText(AccountId accountId, string text)
        {
            lock (_lock)
            {
                var texts = Load();
                texts[accountId.Value] = text ?? "";
                _parsed.Remove(accountId.Value);

                try
                {
                    File.WriteAllText(_filePath, JsonSerializer.Serialize(texts, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Cannot write never-attack.json; the list is kept in memory only until the bot is closed.");
                }
            }
        }

        public bool IsBlocked(AccountId accountId, int x, int y)
        {
            lock (_lock)
            {
                if (!_parsed.TryGetValue(accountId.Value, out var list))
                {
                    var text = Load().TryGetValue(accountId.Value, out var t) ? t : "";
                    list = NeverAttackRules.Parse(text).List;
                    _parsed[accountId.Value] = list;
                }
                return list.Contains(x, y);
            }
        }

        private Dictionary<int, string> Load()
        {
            if (_texts is not null) return _texts;

            try
            {
                _texts = File.Exists(_filePath)
                    ? JsonSerializer.Deserialize<Dictionary<int, string>>(File.ReadAllText(_filePath)) ?? []
                    : [];
            }
            catch (Exception ex)
            {
                // Unreadable file: keep the original untouched on disk (the next save would overwrite it,
                // so say so loudly) and start empty rather than crash every send.
                _logger.Error(ex, "Cannot read never-attack.json - the never-attack list is EMPTY until this is fixed.");
                _texts = [];
            }
            return _texts;
        }
    }
}
