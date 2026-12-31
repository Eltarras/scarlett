using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>A launcher whose installed games the library lists (Experimental channel).</summary>
    /// <param name="Name">Its own name, the same in every language; also how its switch is saved (DisabledSources).</param>
    /// <param name="Link">The kind of link it registers with Windows, which starts its games.</param>
    /// <param name="SameStart">Whether a title added by hand starts this game through the launcher.</param>
    /// <param name="SharesFolders">Several of its games can be in one folder; without it, two records of a folder are one game.</param>
    /// <param name="KeepsMore">Its account has games Scarlett can't list while they aren't installed: All games ends with a tile that opens it.</param>
    internal sealed record LauncherSource(GameSource Source, string Name, string Link, Func<Game, OwnTitle, bool> SameStart, bool SharesFolders = false,
        bool KeepsMore = false);

    /// <summary>What a title added by hand starts, with shortcuts followed.</summary>
    /// <param name="Programs">The programs it runs as.</param>
    /// <param name="Links">The links it opens, or holds in its arguments.</param>
    /// <param name="Arguments">What it passes on to its program.</param>
    internal sealed record OwnTitle(string Key, IReadOnlyList<string> Programs, IReadOnlyList<string> Links, string Arguments);

    /// <summary>
    /// The games of launchers that aren't stores Scarlett works with: Ubisoft Connect, the EA app, Battle.net
    /// and RecompLauncher. They are listed, started through their launcher and handed to it to uninstall; nothing is
    /// installed, and no account is read.
    /// Each launcher reads its own records in a file of its own and is one line in <see cref="All"/>. Here is what they
    /// share: the switches, and which of two copies of one install is listed. Free of Windows calls.
    /// </summary>
    internal static partial class LauncherGames
    {
        internal static readonly IReadOnlyList<LauncherSource> All = new LauncherSource[]
        {
            new(GameSource.Ubisoft, "Ubisoft Connect", "uplay", (game, own) => own.Links.Any(link => UbisoftInstalls.IdFromLink(link) == game.SourceId), KeepsMore: true),
            new(GameSource.Ea, "EA app", "origin2", (game, own) => own.Links.Any(link => EaInstalls.IdsFromLink(link).Contains(game.SourceId, StringComparer.OrdinalIgnoreCase)), KeepsMore: true),
            new(GameSource.BattleNet, "Battle.net", "battlenet", (game, own) => BattleNetInstalls.Starts(game.SourceId, own), SharesFolders: true, KeepsMore: true),
            new(GameSource.RecompLauncher, RecompLauncherInstalls.Name, RecompLauncherInstalls.Link, (game, own) => RecompLauncherInstalls.Starts(game.SourceId, own), SharesFolders: true),
        };

        internal static LauncherSource? Of(GameSource source) => All.FirstOrDefault(launcher => launcher.Source == source);

        /// <summary>Whether its games are listed: on the Experimental channel, unless its switch in Settings → Library is off.</summary>
        internal static bool IsOn(LauncherSource launcher, UpdateChannel channel, ICollection<string> disabled) =>
            ExperimentalFeatures.IsOn(ExperimentalFeature.LauncherGames, channel) && !disabled.Contains(launcher.Name);

        /// <summary>
        /// The launchers the library has a tile for, in <see cref="All"/>'s order: on, installed, and with games of the
        /// player's that Scarlett can't list.
        /// </summary>
        internal static List<GameSource> WithTile(UpdateChannel channel, ICollection<string> disabled, Func<LauncherSource, bool> installed) =>
            All.Where(launcher => launcher.KeepsMore && IsOn(launcher, channel, disabled) && installed(launcher)).Select(launcher => launcher.Source).ToList();

        /// <summary>
        /// The games kept from a list made earlier (the library's cache): none of a launcher that is off now, so a change
        /// of channel or of a switch counts from the start, before the first scan.
        /// </summary>
        internal static List<Game> Allowed(IEnumerable<Game> games, UpdateChannel channel, ICollection<string> disabled) =>
            games.Where(game => Of(game.Source) is not { } launcher || IsOn(launcher, channel, disabled)).ToList();

        // ── Two records of one install ──────────────────────────────────────

        /// <summary>
        /// What a scan found, without the launchers' records of games a store installed: a Steam, Epic, Xbox or GOG game in
        /// the same folder is that store's, though it goes through the launcher as it starts. Of a launcher's own records
        /// for one folder (an edition, an add-on) the first stays.
        /// </summary>
        internal static List<Game> WithoutDoubles(IReadOnlyCollection<Game> found)
        {
            var stores = found.Where(game => Of(game.Source) == null).Select(game => Folder(game.InstallDir)).OfType<string>().ToList();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return found.Where(game => Of(game.Source) is not { } launcher || Folder(game.InstallDir) is not { } folder
                || (!stores.Any(store => Within(folder, store) || Within(store, folder))
                    && taken.Add(launcher.SharesFolders ? $"{folder}|{game.SourceId}" : folder))).ToList();
        }

        /// <summary>
        /// The found games a title added by hand already stands for, by that title's key: it stays, with its art, play time
        /// and options, and the found copy isn't listed until it is removed.
        /// </summary>
        internal static Dictionary<string, Game> AddedByHand(IReadOnlyCollection<Game> found, IEnumerable<OwnTitle> own)
        {
            var games = found.Where(game => Of(game.Source) != null).ToList();
            var same = new Dictionary<string, Game>();
            if (games.Count == 0) return same;
            foreach (var title in own)
                if (games.FirstOrDefault(game => Same(game, title, games)) is { } match) same[title.Key] = match;
            return same;
        }

        private static bool Same(Game game, OwnTitle own, List<Game> all)
        {
            if (Of(game.Source)!.SameStart(game, own)) return true;
            if (Folder(game.InstallDir) is not { } folder) return false;
            // With more than one of them in the folder, nothing says which it is.
            if (own.Programs.Any(program => Within(program, folder)))
                return all.Count(other => string.Equals(Folder(other.InstallDir), folder, StringComparison.OrdinalIgnoreCase)) == 1;
            // A game kept in a part of a shared folder ("World of Warcraft\_retail_") is started by a program above it. With
            // more than one of them there, nothing says which it is.
            return SharedRoot(folder) is { } root
                && own.Programs.Any(program => string.Equals(Parent(program), root, StringComparison.OrdinalIgnoreCase))
                && all.Count(other => SharedRoot(Folder(other.InstallDir) ?? "") is { } theirs && theirs.Equals(root, StringComparison.OrdinalIgnoreCase)) == 1;
        }

        /// <summary>The folder above one named like "_retail_", or null for any other.</summary>
        private static string? SharedRoot(string folder)
        {
            string name = folder[(folder.LastIndexOf('\\') + 1)..];
            return name.Length > 2 && name[0] == '_' && name[^1] == '_' ? Parent(folder) : null;
        }

        private static string? Parent(string path) => path.LastIndexOf('\\') is > 0 and var at ? path[..at] : null;

        private static bool Within(string path, string folder) =>
            path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);

        // ── What the launchers' records have in common ──────────────────────

        /// <summary>
        /// A folder as a launcher wrote it ("C:/Games/X/", in quotes or not) as Windows writes it, without the last "\".
        /// Null when it isn't a folder of its own: empty, not a full path, or a whole drive.
        /// </summary>
        internal static string? Folder(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string folder = path.Trim().Trim('"').Trim().Replace('/', '\\').TrimEnd('\\');
            bool network = folder.StartsWith(@"\\", StringComparison.Ordinal);
            if (!network && !(folder.Length > 3 && char.IsAsciiLetter(folder[0]) && folder[1] == ':' && folder[2] == '\\')) return null;
            // "C:\Games\.." would be something else than it looks like.
            return folder.Split('\\').Any(part => part is "." or "..") ? null : folder;
        }

        /// <summary>The last part of a folder, as a name when nothing better is known.</summary>
        internal static string FolderName(string folder) => folder[(folder.LastIndexOf('\\') + 1)..];

        private static readonly HashSet<string> Logged = new();

        /// <summary>Why a record was left out: once per record and reason, not on every scan.</summary>
        internal static void LogOnce(string launcher, string id, string reason)
        {
            lock (Logged)
                if (!Logged.Add($"{launcher}|{id}|{reason}")) return;
            DebugLogger.Log($"[Library] {launcher}{(id.Length > 0 ? " " + id : "")} left out: {reason}");
        }
    }
}
