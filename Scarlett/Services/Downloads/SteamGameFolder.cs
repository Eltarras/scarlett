using System;
using System.Collections.Generic;
using System.IO;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Whether a Steam game's folder may be deleted with everything in it. Its path is made from the "installdir" in Steam's
    /// record of the game, and a record without one gives steamapps\common itself, which holds every game of that library
    /// ("..", or a full path, gives any folder at all).
    /// </summary>
    internal static class SteamGameFolder
    {
        /// <summary>True only for a folder inside one of the libraries' steamapps\common, never for common itself or anything outside it.</summary>
        /// <param name="folder">The game's folder, as the library has it.</param>
        /// <param name="steamApps">Every Steam library's steamapps folder.</param>
        public static bool MayDelete(string? folder, IEnumerable<string> steamApps)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            try
            {
                // The full path as Windows will use it: "..", "." and dots or spaces at the end are worked out first.
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                foreach (var apps in steamApps)
                {
                    string common = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(apps, "common"))) + Path.DirectorySeparatorChar;
                    if (full.Length > common.Length && full.StartsWith(common, StringComparison.OrdinalIgnoreCase)
                        && full[common.Length..].Trim('.', ' ', Path.DirectorySeparatorChar).Length > 0) return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { } // not a path at all
            return false;
        }
    }
}
