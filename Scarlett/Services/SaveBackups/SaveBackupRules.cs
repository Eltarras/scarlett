using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>What to do about a game's saves, from the preview of a backup.</summary>
    internal enum SaveLook
    {
        /// <summary>The name isn't in Ludusavi's list any more.</summary>
        Unknown,
        /// <summary>No saves were found.</summary>
        Nothing,
        /// <summary>The newest copy has all of it already.</summary>
        Same,
        /// <summary>Every save is older than the newest copy: an older one was put back and not played on. Copying it would push newer copies out.</summary>
        Older,
        /// <summary>There is something to copy.</summary>
        Changed,
    }

    /// <summary>
    /// The rules of save backups: which games, when, and what must be true before saves are written over. No WinUI:
    /// linked into the tests.
    /// </summary>
    internal static class SaveBackupRules
    {
        public const int DefaultCopies = 5, FewestCopies = 1, MostCopies = 20;

        /// <summary>How many copies made before a restore are kept, apart from the player's own number.</summary>
        public const int CopiesBeforeRestoring = 5;

        /// <summary>
        /// How many of those are kept while one is made. All of them when one of them is what is put back: with the usual
        /// number the new one could push out the very copy the player picked. The next restore takes it back to the usual.
        /// </summary>
        public static int KeptBeforeRestoring(bool puttingOneBack) => puttingOneBack ? byte.MaxValue : CopiesBeforeRestoring;

        /// <summary>The folder in a game's folder with the copies made before a restore. Never translated: it is looked up by this name.</summary>
        public const string BeforeRestoring = "Before restoring";

        /// <summary>Ludusavi's list is downloaded again after a day, and after an hour when that failed.</summary>
        public static readonly TimeSpan ListAge = TimeSpan.FromDays(1), ListRetry = TimeSpan.FromHours(1);

        /// <summary>
        /// The games saves are backed up for: the ones added by hand, which no store keeps saves of. Other sources without
        /// cloud saves (GOG without Galaxy, Epic games Scarlett starts itself) can be let in here.
        /// </summary>
        public static bool Covers(Game game) => game is { Source: GameSource.Manual, IsApp: false };

        public static int Copies(int chosen) => Math.Clamp(chosen, FewestCopies, MostCopies);

        /// <summary>Whether a game that was played is to be backed up now by itself. It never is while it runs or is suspended.</summary>
        /// <param name="canTell">Scarlett knows a program or folder of the game, so not seeing it means it isn't running.</param>
        /// <param name="tried">It failed since the game was last played: only a new session, or Scarlett's next start, tries again.</param>
        public static bool IsDue(bool played, bool running, bool suspended, bool starting, bool canTell, bool tried) =>
            played && canTell && !running && !suspended && !starting && !tried;

        /// <summary>Whether the list is to be downloaded now.</summary>
        public static bool ListIsOld(DateTimeOffset? downloaded, DateTimeOffset? failed, DateTimeOffset now) =>
            !(downloaded is { } at && now >= at && now - at < ListAge) && !(downloaded != null && failed is { } no && now >= no && now - no < ListRetry);

        /// <summary>
        /// What a preview says. Older is Ludusavi's own rule for --ask-downgrade, which asks on the console where nobody
        /// can answer: something changed, and every file there is was last written before the newest copy was made. A file
        /// that is gone counts as older.
        /// </summary>
        public static SaveLook Look(SaveRun preview, DateTimeOffset? newestCopy, Func<string, DateTimeOffset?> written)
        {
            if (!preview.Known) return SaveLook.Unknown;
            if (preview.Nothing) return SaveLook.Nothing;
            if (newestCopy == null) return SaveLook.Changed;
            if (preview.Same) return SaveLook.Same;
            var present = preview.Present.ToList();
            return present.Count > 0 && present.All(f => written(f.Path) is not { } at || at < newestCopy) ? SaveLook.Older : SaveLook.Changed;
        }

        /// <summary>
        /// The saves a restore would write over that the copy made just before it doesn't have. There must be none, or what
        /// the player has now would be lost: the restore is then given up.
        /// </summary>
        /// <param name="kept">What the copy made before the restore holds, or null when there was nothing to copy.</param>
        public static IReadOnlyList<string> NotKept(SaveRun restore, SaveRun? kept, Func<string, bool> exists)
        {
            var files = Paths(kept?.Present);
            var keys = Paths(kept?.Registry.Where(r => r.Change != "Removed"));
            return restore.Files.Where(f => exists(f.Path) && !files.Contains(Plain(f.Path))).Select(f => f.Path)
                .Concat(restore.Registry.Where(r => r.Change is "Different" or "Same" && !keys.Contains(Plain(r.Path))).Select(r => r.Path)).ToList();
        }

        private static HashSet<string> Paths(IEnumerable<SaveItem>? items) =>
            (items ?? []).Where(i => !i.Failed).Select(i => Plain(i.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        private static string Plain(string path) => path.Replace('\\', '/').TrimEnd('/');

        /// <summary>
        /// A folder's name for a game's copies, one no other game has: <paramref name="taken"/>. What Windows doesn't allow
        /// in a name becomes "_".
        /// </summary>
        public static string FolderName(string game, IEnumerable<string> taken)
        {
            var name = string.Concat(game.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c)).Trim();
            if (name.Length > 60) name = name[..(char.IsHighSurrogate(name[59]) ? 59 : 60)];
            name = name.TrimEnd('.', ' ');
            if (name.Length == 0) name = "Game";
            // CON, NUL, COM1 …: not a name for a folder, also not with an ending.
            var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsDigit(stem[3]))) name = "_" + name;
            var others = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var own = name;
            for (int n = 2; others.Contains(own); n++) own = $"{name} ({n})";
            return own;
        }

        /// <summary>
        /// Whether a game's save folder and the folder for copies can be used together: neither may be in the other, or
        /// each backup would copy the ones before it.
        /// </summary>
        public static bool Apart(string saves, string copies) => !IsIn(saves, copies) && !IsIn(copies, saves);

        private static bool IsIn(string path, string folder) =>
            (Plain(path) + "/").StartsWith(Plain(folder) + "/", StringComparison.OrdinalIgnoreCase);

        /// <summary>A folder as a settings row has room for beside its label: a long path by its last two names.</summary>
        public static string ShortPath(string path)
        {
            if (path.Length <= LongestPath) return path;
            var names = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
            string two = "…\\" + string.Join('\\', names[^Math.Min(2, names.Length)..]);
            return two.Length <= LongestPath ? two : "…\\" + names[^1];
        }

        private const int LongestPath = 44;
    }
}
