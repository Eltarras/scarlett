using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// What Steam's own text files say is installed: its library folders (libraryfolders.vdf) and each app's record
    /// (appmanifest_*.acf). Apart from <see cref="GameSources"/> so it can be tested without Windows.
    /// </summary>
    internal static partial class SteamManifest
    {
        /// <summary>
        /// An installed game, demo or playtest, or software (Library → Apps). Folder is its folder's name under steamapps\common. IsSoftware is
        /// null when Steam's cache doesn't say (see <see cref="LibraryCatalog.IsApp"/>).
        /// </summary>
        internal sealed record Installed(string AppId, string Name, string Folder, long LastPlayed, bool? IsSoftware);

        // Tools and runtimes that Steam installs alongside games.
        private static readonly HashSet<string> SteamToolIds = new()
        {
            "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "961940", "1826330", "250820", "1887720", "2805730", "3658110",
        };

        /// <summary>The "steamapps" folder of every library libraryfolders.vdf lists, whether or not it is there now.</summary>
        public static IEnumerable<string> LibraryFolders(string text)
        {
            var root = VdfNode.Parse(text).Child("libraryfolders");
            foreach (var lib in root?.Children.Values ?? Enumerable.Empty<VdfNode>())
            {
                var path = lib.Get("path");
                if (string.IsNullOrEmpty(path)) continue;
                yield return Path.Combine(path.Replace("\\\\", "\\"), "steamapps");
            }
        }

        /// <summary>The app an appmanifest records, or null when it isn't a fully installed game, demo, playtest or software.</summary>
        /// <param name="info">What Steam's cache knows of each app (<see cref="SteamAppInfo"/>).</param>
        public static Installed? Read(string text, IReadOnlyDictionary<string, SteamAppInfo.App> info) => Read(Record(text), info);

        /// <summary>An appmanifest's fields, or null when it has none; the updates are read from the same ones (Updates.SteamUpdate).</summary>
        public static VdfNode? Record(string text) => VdfNode.Parse(text).Child("AppState");

        public static Installed? Read(VdfNode? st, IReadOnlyDictionary<string, SteamAppInfo.App> info)
        {
            if (st == null) return null;

            var id = st.Get("appid");
            var name = st.Get("name");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return null;
            if (SteamToolIds.Contains(id) || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)) return null;
            // Steam's type for the app: demos and playtests are games to play, software goes to Apps; tools, DLC and the rest aren't listed.
            var kind = info.GetValueOrDefault(id);
            if (kind is { IsGame: false, IsDemo: false, IsPlaytest: false, IsSoftware: false }) return null;
            // StateFlags bit 4 = fully installed
            if (!int.TryParse(st.Get("StateFlags"), out var flags) || (flags & 4) == 0) return null;

            long.TryParse(st.Get("LastPlayed"), out var lastPlayed);
            return new Installed(id, Title(name, kind, info), st.Get("installdir") ?? "", lastPlayed, kind?.Type == null ? null : kind.IsSoftware);
        }

        /// <summary>
        /// The app's name, with "Demo" or "Playtest" after it when only Steam's type says so. Some are named exactly like their
        /// full game ("Goodbye Seoul"), and copies with the same name share a tile, a page and its art
        /// (<see cref="LibraryCatalog"/>): the demo would pass for the game.
        /// </summary>
        private static string Title(string name, SteamAppInfo.App? kind, IReadOnlyDictionary<string, SteamAppInfo.App> info)
        {
            if (kind is not ({ IsDemo: true } or { IsPlaytest: true })) return name;
            bool says = (kind.IsDemo ? DemoWord() : PlaytestWord()).IsMatch(name);
            bool sameAsFull = kind.FullGame is string full && info.GetValueOrDefault(full) is { } game
                && LibraryCatalog.TitleKey(game.Name) == LibraryCatalog.TitleKey(name);
            return says && !sameAsFull ? name : name + (kind.IsDemo ? " Demo" : " Playtest");
        }

        // As a word of its own: "Demonologist" and "Demolition Derby" say nothing of a demo.
        [GeneratedRegex(@"(?<!\p{L})demo(?!\p{L})|демо|体験版|體驗版|试玩|試玩|체험판|데모", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex DemoWord();

        [GeneratedRegex(@"play[ -]?test|(?<!\p{L})(alpha|beta|test)(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex PlaytestWord();
    }
}
