using System.Text.Json;
using MainCore.Commands.Features.NeverAttack;

namespace MainCore.Services
{
    public interface IOasisCoordinateStore
    {
        // The text exactly as the user typed it (shown back in the Account setting tab).
        string GetText(AccountId accountId);

        void SaveText(AccountId accountId, string text);

        // The coordinates the user typed (invalid lines are ignored here; the settings tab rejects them on save).
        IReadOnlyCollection<(int X, int Y)> GetCoordinates(AccountId accountId);
    }

    // 2026-12-18 (user request, typed oasis coordinates for Oasis scout): kept in its own JSON file next to TBS.db, like TelegramNotifier, because the
    // AccountSetting table only stores ints and a coordinate list needs no DB schema change.
    // The parsed list is cached per account and rebuilt only when the text is saved.
    [RegisterSingleton<IOasisCoordinateStore, OasisCoordinateStore>]
    public sealed class OasisCoordinateStore : IOasisCoordinateStore
    {
        private readonly ILogger _logger;
        private readonly string _filePath = Path.Combine(AppContext.BaseDirectory, "oasis-list.json");
        private readonly object _lock = new();
        private Dictionary<int, string>? _texts;
        private readonly Dictionary<int, NeverAttackList> _parsed = [];

        public OasisCoordinateStore(ILogger logger)
        {
            _logger = logger.ForContext<OasisCoordinateStore>();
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
                    _logger.Warning(ex, "Cannot write oasis-list.json; the list is kept in memory only until the bot is closed.");
                }
            }
        }

        public IReadOnlyCollection<(int X, int Y)> GetCoordinates(AccountId accountId)
        {
            lock (_lock)
            {
                if (!_parsed.TryGetValue(accountId.Value, out var list))
                {
                    var text = Load().TryGetValue(accountId.Value, out var t) ? t : "";
                    list = NeverAttackRules.Parse(text).List;
                    _parsed[accountId.Value] = list;
                }
                return list.Coordinates;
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
                _logger.Error(ex, "Cannot read oasis-list.json - the oasis list is EMPTY until this is fixed.");
                _texts = [];
            }
            return _texts;
        }
    }
}
