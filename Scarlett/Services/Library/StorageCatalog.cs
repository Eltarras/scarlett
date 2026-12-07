using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>Settings → Storage → Sort by, in the order the picker lists them.</summary>
    public enum StorageSort { Size, LastPlayed, Name }

    /// <summary>What a drive is called in Settings → Storage (the page adds the letter: "Internal SSD (C:)").</summary>
    public enum DriveNameKind { InternalSsd, SystemDrive, MicroSd, Removable, Label, Plain }

    /// <summary>
    /// One ready drive as Settings → Storage shows it. <paramref name="Letter"/> is "C:". <paramref name="MicroSd"/>: the
    /// storage bus is SD or MMC.
    /// </summary>
    internal sealed record StorageDrive(string Letter, string? Label, bool System, bool Removable, bool MicroSd, long Free, long Total)
    {
        /// <summary>How full the drive is (0–1), for the usage bar.</summary>
        public double Used => Total > 0 ? Math.Clamp(1 - (double)Free / Total, 0, 1) : 0;
    }

    /// <summary>
    /// The decisions behind Settings → Storage: the order of the installed games, the drive filter, how much of each drive
    /// is games, what a drive is called and what the summary line counts. Pure (no WinUI, no file system) so it is tested
    /// on its own; the page turns the results into text.
    /// </summary>
    internal static class StorageCatalog
    {
        /// <summary>
        /// The games in the chosen order. Size: largest first, games whose size isn't known yet last. Last played: the
        /// least recently played first (never played before everything), ties by size, largest first; the point is
        /// finding what to remove. Name: A–Z in the current culture, ignoring case. Every order falls back to the name so
        /// the list doesn't shuffle between rebuilds.
        /// </summary>
        public static List<Game> Sort(IEnumerable<Game> games, StorageSort sort, Func<Game, long?> size)
        {
            var names = StringComparer.CurrentCultureIgnoreCase;
            var list = games.ToList();
            long Known(Game g) => size(g) is long bytes && bytes > 0 ? bytes : -1;
            return sort switch
            {
                StorageSort.LastPlayed => list
                    .OrderBy(g => Math.Max(0, g.LastPlayed))
                    .ThenByDescending(Known)
                    .ThenBy(g => g.Name, names).ToList(),
                StorageSort.Name => list.OrderBy(g => g.Name, names).ToList(),
                _ => list
                    .OrderByDescending(Known)
                    .ThenBy(g => g.Name, names).ToList(),
            };
        }

        /// <summary>The drive a game is installed on ("C:"), or null when its folder isn't on a lettered drive.</summary>
        public static string? DriveOf(Game game) => DriveOf(game.InstallDir);

        /// <summary>"C:" for "c:\Games\Hades"; null for a UNC path, a relative path or nothing.</summary>
        public static string? DriveOf(string? path) =>
            path is { Length: >= 2 } && path[1] == ':' && char.IsAsciiLetter(path[0]) ? char.ToUpperInvariant(path[0]) + ":" : null;

        /// <summary>The games on <paramref name="drive"/> ("C:", any case), or all of them when it is null.</summary>
        public static List<Game> OnDrive(IEnumerable<Game> games, string? drive) =>
            drive == null ? games.ToList()
            : games.Where(g => string.Equals(DriveOf(g), drive, StringComparison.OrdinalIgnoreCase)).ToList();

        /// <summary>The drives the games are on, in letter order (games without a drive letter left out).</summary>
        public static List<string> Drives(IEnumerable<Game> games) =>
            games.Select(DriveOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>How many bytes of each drive are the games' (only sizes that are known; drives without one left out).</summary>
        public static Dictionary<string, long> TotalsByDrive(IEnumerable<Game> games, Func<Game, long?> size)
        {
            var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var game in games)
            {
                if (DriveOf(game) is not { } drive || size(game) is not long bytes || bytes <= 0) continue;
                totals[drive] = totals.GetValueOrDefault(drive) + bytes;
            }
            return totals;
        }

        /// <summary>
        /// What a drive is called: the system drive is the internal SSD on a handheld and the system drive on a living-room
        /// PC; an SD or MMC card is the microSD card; another removable drive a removable drive; another fixed drive goes by
        /// its volume label, or plainly "Drive" without one.
        /// </summary>
        public static DriveNameKind NameKind(bool system, bool microSd, bool removable, string? label, bool livingRoom)
        {
            if (system) return livingRoom ? DriveNameKind.SystemDrive : DriveNameKind.InternalSsd;
            if (microSd) return DriveNameKind.MicroSd;
            if (removable) return DriveNameKind.Removable;
            return string.IsNullOrWhiteSpace(label) ? DriveNameKind.Plain : DriveNameKind.Label;
        }

        /// <summary>
        /// The figures the summary line shows: the system drive's free space and, when a microSD card is in, the card's
        /// (the first one, by letter). Null where there is no such drive.
        /// </summary>
        public static (long? System, long? MicroSd) SummaryFigures(IEnumerable<StorageDrive> drives)
        {
            var list = drives.OrderBy(d => d.Letter, StringComparer.OrdinalIgnoreCase).ToList();
            long? system = list.FirstOrDefault(d => d.System)?.Free;
            long? card = list.FirstOrDefault(d => d.MicroSd && !d.System)?.Free;
            return (system, card);
        }

        /// <summary>The key a measured size is kept under: the game and its folder, so a reinstall elsewhere is measured anew.</summary>
        public static string SizeKey(Game game) => game.Key + "|" + (game.InstallDir ?? "");
    }
}
