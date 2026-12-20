using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Whether a game is listed under Games or Apps, kept across scans when a scan can't tell (#334): Steam's record of
    /// an app's type may be unreadable for a while (Steam writing the file), and a scan then took every Steam app for a
    /// game. A type Steam does give always wins.
    /// </summary>
    internal static class KnownClass
    {
        /// <summary>Each scanned game whose type the scan couldn't tell takes <see cref="Game.IsApp"/> from the copy with
        /// the same key in <paramref name="before"/>, when there is one.</summary>
        public static void Keep(IEnumerable<Game> scanned, IEnumerable<Game> before)
        {
            Dictionary<string, bool>? known = null;
            foreach (var g in scanned)
            {
                if (!g.TypeUnknown) continue;
                if (known == null)
                {
                    known = new();
                    foreach (var old in before) known[old.Key] = old.IsApp;
                }
                if (known.TryGetValue(g.Key, out var isApp)) g.IsApp = isApp;
            }
        }
    }
}
