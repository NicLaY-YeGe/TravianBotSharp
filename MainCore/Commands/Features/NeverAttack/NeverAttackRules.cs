using System.Text.RegularExpressions;

namespace MainCore.Commands.Features.NeverAttack
{
    // 2026-12-18 (user request): "coordinates I type must NEVER be attacked, even if it is an oasis".
    // The list is typed as text (one coordinate per line) in the Account setting tab; this file is
    // the pure part: parsing that text and answering "is (x|y) on the list". The check itself runs
    // inside SendTroopsCommand, the single place every attack / raid send passes through
    // (Raid List, Oasis Scout, Scout auto attack, Sync/Wave Attack, ...), so no task can forget it.
    public sealed class NeverAttackList
    {
        public static readonly NeverAttackList Empty = new([]);

        private readonly HashSet<(int X, int Y)> _coordinates;

        public NeverAttackList(IEnumerable<(int X, int Y)> coordinates)
        {
            _coordinates = [.. coordinates];
        }

        public int Count => _coordinates.Count;

        public bool Contains(int x, int y) => _coordinates.Contains((x, y));

        public IReadOnlyCollection<(int X, int Y)> Coordinates => _coordinates;
    }

    public sealed record NeverAttackParseResult(NeverAttackList List, IReadOnlyList<string> InvalidLines);

    public static class NeverAttackRules
    {
        // Larger than any real Travian map (radius 400 at most); only rejects typos like "99999|1".
        public const int MaxAbsCoordinate = 1000;

        // "12|-34", "(12|-34)", "12 | -34", "12,-34", "12 -34" - optionally followed by a note
        // ("12|-34 Ali's village"). Travian's own copy-paste (bidi marks, U+2212 minus) is
        // normalised first.
        private static readonly Regex CoordinateLine = new(
            @"^\(?\s*(?<x>-?\d{1,4})\s*(?:[|,/;]\s*|\s+)(?<y>-?\d{1,4})\s*\)?(?:\s+.*)?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static NeverAttackParseResult Parse(string? text)
        {
            var coordinates = new List<(int X, int Y)>();
            var invalid = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return new(NeverAttackList.Empty, invalid);

            foreach (var rawLine in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = NormalizeLine(rawLine);
                if (line.Length == 0 || line.StartsWith('#')) continue;

                var match = CoordinateLine.Match(line);
                if (!match.Success
                    || !int.TryParse(match.Groups["x"].Value, out var x)
                    || !int.TryParse(match.Groups["y"].Value, out var y)
                    || Math.Abs(x) > MaxAbsCoordinate
                    || Math.Abs(y) > MaxAbsCoordinate)
                {
                    invalid.Add(rawLine.Trim());
                    continue;
                }

                coordinates.Add((x, y));
            }

            return new(new NeverAttackList(coordinates), invalid);
        }

        public static bool IsBlocked(string? text, int x, int y) => Parse(text).List.Contains(x, y);

        // Invisible bidi characters out, real minus / dashes to '-', whitespace collapsed.
        private static string NormalizeLine(string line)
        {
            var sb = new System.Text.StringBuilder(line.Length);
            foreach (var c in line)
            {
                if ((c >= '\u200B' && c <= '\u200F') || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069') || c == '\uFEFF') continue;
                sb.Append(c is '\u2212' or '\u2013' or '\u2014' or '\u2012' ? '-' : c);
            }
            return sb.ToString().Trim();
        }
    }
}
