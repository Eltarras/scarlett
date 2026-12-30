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
        /// <param name="complete">Steam has just given the account's own list, so that everything else isn't owned.</param>
        public static List<string> Yours(string folder, string? userId, IReadOnlyCollection<string> art, ICollection<string> listed, bool complete)
        {
            var others = art.Where(id => !listed.Contains(id)).ToList();
            if (userId == null) return others;
            var file = Path.Combine(folder, $"steam-not-owned-{userId}.txt");
            try
            {
                if (complete)
                {
                    // Written beside the file first and moved over it, so a failed write leaves what was remembered.
                    File.WriteAllLines(file + ".part", others);
                    File.Move(file + ".part", file, overwrite: true);
                    return [];
                }
                if (!File.Exists(file)) return others;
                var known = File.ReadAllLines(file).ToHashSet();
                return others.Where(id => !known.Contains(id)).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DebugLogger.Log($"[Steam] what isn't owned couldn't be {(complete ? "kept" : "read")}: {ex.GetType().Name}");
                return complete ? [] : others;
            }
        }
    }
}
