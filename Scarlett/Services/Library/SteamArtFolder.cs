using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Which of the games Steam keeps art for on this PC (<c>appcache\librarycache</c>) may be listed as yours. Steam keeps
    /// art for everything its own library shows: your games, but also those of your Steam Family and of other accounts on
    /// the PC. Only Steam's list of owned games tells them apart, so what it doesn't name is left out, and remembered for
    /// when there is no list (at start, offline, or once the sign-in has expired). No WinUI here.
    /// </summary>
    internal static class SteamArtFolder
    {
        /// <summary>The games with art to list beside <paramref name="listed"/>.</summary>
        /// <param name="folder">Where what isn't owned is remembered, in a file per account.</param>
        /// <param name="listed">The games already listed.</param>
        /// <param name="keep">Games to list all the same: something says they may be yours (<see cref="Played"/>).</param>
        /// <param name="complete">Steam has just given the account's own list, so that everything else isn't owned.</param>
        public static List<string> Yours(string folder, string? userId, IReadOnlyCollection<string> art, ICollection<string> listed,
            ICollection<string> keep, bool complete)
        {
            var others = art.Where(id => !listed.Contains(id)).ToList();
            if (userId == null) return others;
            var file = Path.Combine(folder, $"steam-not-owned-{userId}.txt");
            try
            {
                if (complete)
                {
                    // Written beside the file first and moved over it, so a failed write leaves what was remembered.
                    File.WriteAllLines(file + ".part", others.Where(id => !keep.Contains(id)));
                    File.Move(file + ".part", file, overwrite: true);
                    return others.Where(keep.Contains).ToList();
                }
                if (!File.Exists(file)) return others;
                var known = File.ReadAllLines(file).ToHashSet();
                return others.Where(id => keep.Contains(id) || !known.Contains(id)).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DebugLogger.Log($"[Steam] what isn't owned couldn't be {(complete ? "kept" : "read")}: {ex.GetType().Name}");
                return complete ? others.Where(keep.Contains).ToList() : others;
            }
        }

        /// <summary>
        /// The games an account has played, by its own <c>localconfig.vdf</c>. One of them missing from Steam's list may be
        /// yours all the same (nothing says that Steam lists private ones), so it stays: a family game played once does too.
        /// </summary>
        public static HashSet<string> Played(string localConfig)
        {
            var apps = VdfNode.Parse(localConfig).Child("UserLocalConfigStore")?.Child("Software")?.Child("Valve")?.Child("Steam")?.Child("apps");
            bool Some(VdfNode app, string value) => long.TryParse(app.Get(value), out long n) && n > 0;
            return apps?.Children.Where(app => Some(app.Value, "Playtime") || Some(app.Value, "LastPlayed")).Select(app => app.Key).ToHashSet() ?? [];
        }

        /// <summary>The same for the account with this SteamID, from Steam's folder. Empty when its file can't be read.</summary>
        public static HashSet<string> PlayedBy(string steam, string userId)
        {
            try
            {
                if (SteamAccounts.AccountIdOf(userId) is not (> 0 and var id)) return [];
                var file = Path.Combine(steam, "userdata", id.ToString(), "config", "localconfig.vdf");
                return File.Exists(file) ? Played(File.ReadAllText(file)) : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DebugLogger.Log($"[Steam] the games played can't be read: {ex.GetType().Name}");
                return [];
            }
        }
    }
}
