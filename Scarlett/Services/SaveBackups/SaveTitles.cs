using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>A game in Ludusavi's list. <paramref name="AliasOf"/>: only another name of that game, which is the one backed up.</summary>
    internal sealed record SaveTitle(string Title, string? AliasOf = null)
    {
        /// <summary>The name Ludusavi backs it up under.</summary>
        public string Primary => AliasOf ?? Title;
    }

    /// <summary>
    /// Which game of Ludusavi's list one in the library is. <paramref name="Sure"/> is null when the player has to say;
    /// <paramref name="Likely"/> are the names to offer then, the best first (none: nothing in the list is like it).
    /// </summary>
    internal sealed record SaveMatch(string? Sure, IReadOnlyList<string> Likely);

    /// <summary>
    /// Finds a game in Ludusavi's list (manifest.yaml) by its name. Only a name that is the same, apart from capitals,
    /// accents, punctuation and a year in brackets, and that only one game has, is sure: backing up another game's saves
    /// would leave the player thinking theirs are safe. The list is read from the disk, so no name leaves the device.
    /// No WinUI: linked into the tests.
    /// </summary>
    internal static class SaveTitles
    {
        /// <summary>How many names are offered.</summary>
        internal const int Offered = 8;

        /// <summary>How much of two names must be the same words for one to be offered for the other.</summary>
        private const double LeastAlike = 0.3;
        private const double LeastAlikeByOneWord = 0.5;

        /// <summary>
        /// The names in the list. It is YAML with one game per top-level key and is about 18 MB, so only those lines are
        /// read (and the "alias" right under them), not the whole tree.
        /// </summary>
        public static IEnumerable<SaveTitle> Read(TextReader list)
        {
            string? title = null, alias = null;
            while (list.ReadLine() is { } line)
            {
                if (line.Length == 0) continue;
                if (line[0] is ' ' or '#')
                {
                    if (title != null && line.StartsWith("  alias: ", StringComparison.Ordinal)) alias = Unquoted(line[9..].Trim());
                    continue;
                }
                if (title != null) yield return new SaveTitle(title, alias);
                (title, alias) = (Key(line), null);
            }
            if (title != null) yield return new SaveTitle(title, alias);
        }

        private static string? Key(string line)
        {
            var key = line.TrimEnd();
            int end = key.EndsWith(": {}", StringComparison.Ordinal) ? key.Length - 4 : key.EndsWith(':') ? key.Length - 1 : 0;
            return end == 0 ? null : Unquoted(key[..end]);
        }

        /// <summary>A YAML scalar as text; null for one this can't read.</summary>
        internal static string? Unquoted(string text)
        {
            if (text.Length < 2 || text[0] is not ('"' or '\'')) return text.Length == 0 ? null : text;
            if (text[^1] != text[0]) return null;
            var inner = text[1..^1];
            if (text[0] == '\'') return inner.Replace("''", "'");
            var read = new StringBuilder(inner.Length);
            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] != '\\') { read.Append(inner[i]); continue; }
                if (++i >= inner.Length) return null;
                int digits = inner[i] switch { 'x' => 2, 'u' => 4, 'U' => 8, _ => 0 };
                if (digits == 0)
                {
                    if (inner[i] is not ('"' or '\\' or '/' or ' ')) return null;
                    read.Append(inner[i]);
                    continue;
                }
                if (i + digits >= inner.Length) return null;
                if (!int.TryParse(inner.AsSpan(i + 1, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code)
                    || code is < 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF)) return null;
                read.Append(char.ConvertFromUtf32(code));
                i += digits;
            }
            return read.ToString();
        }

        /// <summary>The game called <paramref name="name"/>, when there is no doubt, and the names like it.</summary>
        public static SaveMatch Find(IEnumerable<SaveTitle> titles, string name)
        {
            var words = Words(name);
            if (words.Length == 0) return new SaveMatch(null, []);
            string same = string.Join(' ', words), joined = string.Concat(words);
            var exact = new HashSet<string>(StringComparer.Ordinal);
            var like = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var title in titles)
            {
                var theirs = Words(title.Title);
                if (theirs.Length == 0) continue;
                double alike;
                if (string.Join(' ', theirs) == same)
                {
                    exact.Add(title.Primary);
                    alike = 3;
                }
                else if (string.Concat(theirs) == joined) alike = 2; // "StardewValley", as a program is called
                else
                {
                    int common = words.Intersect(theirs).Count();
                    if (common == 0) continue;
                    alike = 2.0 * common / (words.Length + theirs.Length);
                    // All of the name is in the title ("Witcher 3"), or the title in the name ("Celeste v1.4").
                    if (common == Math.Min(words.Distinct().Count(), theirs.Distinct().Count())) alike += 0.25;
                    // One word in common says little when both have others: half the list is some quest.
                    if (alike < (common == 1 ? LeastAlikeByOneWord : LeastAlike)) continue;
                }
                like[title.Primary] = Math.Max(alike, like.GetValueOrDefault(title.Primary));
            }
            var likely = like.OrderByDescending(l => l.Value).ThenBy(l => l.Key.Length).ThenBy(l => l.Key, StringComparer.Ordinal)
                .Take(Offered).Select(l => l.Key).ToList();
            return new SaveMatch(exact.Count == 1 ? exact.First() : null, likely);
        }

        /// <summary>A name's words as they are compared: no capitals, accents, punctuation, trademark signs or year at the end.</summary>
        internal static string[] Words(string name)
        {
            var trimmed = name.Trim();
            // "Doom (2016)": the list tells games of one name apart like this, and the player's name rarely has it.
            if (trimmed.Length > 7 && trimmed[^1] == ')' && trimmed[^6] == '(' && trimmed[^5..^1].All(char.IsAsciiDigit)) trimmed = trimmed[..^6];
            var plain = new StringBuilder(trimmed.Length);
            foreach (char c in trimmed.Normalize(NormalizationForm.FormD))
            {
                if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '‘' or '™' or '®' or '©') continue;
                if (c == '&') plain.Append(" and ");
                else plain.Append(char.IsLetterOrDigit(c) || char.IsSurrogate(c) ? char.ToLowerInvariant(c) : ' ');
            }
            return plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
