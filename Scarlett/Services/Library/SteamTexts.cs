using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Steam's own texts in the language Steam is set to, from the files of its interface (steamui, client of December
    /// 2026). They are programs, one for each language, and one of the big ones lists them:
    /// <code>
    /// "../../localization/steamui_german.json":()=>Dn(()=>import(`./chunk~06c1c17432.js?contenthash=…`),[],import.meta.url)
    /// </code>
    /// In a language's own file every text is a variable, and a list says which name it has. Short ones can be in the list
    /// itself:
    /// <code>
    /// var a=`Trotzdem spielen`,…;var x={CloudSyncFailed_AppLaunch_Continue:a,Button_OK:`OK`,…}
    /// </code>
    /// Whatever isn't found exactly so is null: a text is never guessed. No files are read here.
    /// </summary>
    internal sealed class SteamTexts
    {
        private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);

        /// <summary>The text with this name. Null when it isn't there, or isn't one text.</summary>
        public string? this[string name] => _texts.GetValueOrDefault(name);

        /// <summary>Takes these texts out of a language's files, which are over a megabyte each.</summary>
        /// <param name="files">What the files hold ("steamui", "shared"), in the order they are looked through.</param>
        public SteamTexts(IReadOnlyCollection<string> files, IEnumerable<string> names)
        {
            foreach (string name in names)
                if (Look(files, name) is { } text) _texts[name] = text;
        }

        /// <summary>The file with this language's texts, by the list in <paramref name="code"/>. Null when it lists none.</summary>
        /// <param name="set">"steamui" or "shared".</param>
        /// <param name="language">Steam's name for the language ("german").</param>
        public static string? FileOf(string code, string set, string language)
        {
            if (language.Length == 0 || !language.All(char.IsAsciiLetterOrDigit)) return null;
            string name = $"/{set}_{language}.json\":()=>";
            int at = code.IndexOf(name, StringComparison.Ordinal);
            if (at < 0) return null;
            var m = Import.Match(code, at + name.Length, Math.Min(160, code.Length - at - name.Length));
            return m.Success ? m.Groups[1].Value : null;
        }

        private static readonly Regex Import = new(@"^[^`""]{0,60}import\(`\./([\w~.-]+\.js)[?`]", RegexOptions.CultureInvariant);

        private static string? Look(IEnumerable<string> files, string name)
        {
            foreach (string file in files)
            {
                var listed = Regex.Match(file, @"[{,]""?" + Regex.Escape(name) + @"""?:(?:([\w$]+)[,}]|(?=[`""']))", RegexOptions.CultureInvariant);
                if (!listed.Success) continue;
                if (!listed.Groups[1].Success) return Literal(file, listed.Index + listed.Length);
                var set = Regex.Matches(file, @"(?<![\w$.])" + Regex.Escape(listed.Groups[1].Value) + @"=(?=[`""'])", RegexOptions.CultureInvariant);
                return set.Count == 1 ? Literal(file, set[0].Index + set[0].Length) : null;
            }
            return null;
        }

        /// <summary>The text in quotes that starts here, as the program would read it.</summary>
        private static string? Literal(string file, int start)
        {
            char quote = file[start];
            var text = new StringBuilder();
            for (int i = start + 1; i < file.Length; i++)
            {
                char c = file[i];
                if (c == quote) return text.ToString();
                if (quote == '`' && c == '$' && i + 1 < file.Length && file[i + 1] == '{') return null; // put together while it runs
                if (c != '\\') { text.Append(c); continue; }
                if (++i >= file.Length) return null;
                switch (file[i])
                {
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 't': text.Append('\t'); break;
                    case '\r' or '\n': break; // goes on in the next line
                    case 'u' when i + 4 < file.Length && ushort.TryParse(file.AsSpan(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort code):
                        text.Append((char)code);
                        i += 4;
                        break;
                    case 'u' or 'x' or '0': return null;
                    default: text.Append(file[i]); break;
                }
            }
            return null;
        }
    }
}
