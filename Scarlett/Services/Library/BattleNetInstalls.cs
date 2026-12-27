using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Battle.net's installed games, from the file its Agent keeps them in (ProgramData\Battle.net\Agent\product.db, in
    /// protobuf's format), or from Windows' installed apps where that file isn't there. Battle.net starts a game by a short
    /// code of its own, which none of these records has: <see cref="Titles"/> lists the ones known, and a game that isn't on
    /// it is left out with a line in the log. None of this is documented by Blizzard.
    /// </summary>
    internal static partial class BattleNetInstalls
    {
        /// <summary>A game Battle.net can be asked to start.</summary>
        /// <param name="Code">What it is started by; also how the library knows it.</param>
        /// <param name="Products">Battle.net's names for its installs, where they aren't the code itself.</param>
        internal sealed record Title(string Code, string Name, params string[] Products);

        /// <summary>One install in Battle.net's records.</summary>
        /// <param name="Playable">Whether it can be played now; null when the record doesn't say.</param>
        internal sealed record Product(string Uid, string? Kind, string? Folder, string? Subfolder, bool? Playable);

        internal sealed record Install(string Code, string Name, string Folder);

        // The codes are collected by players, not published. WoWC starts whichever Classic version was chosen last in Battle.net,
        // so the Classic versions are one title.
        internal static readonly IReadOnlyList<Title> Titles = new Title[]
        {
            new("WoWF", "World of Warcraft Forever", "wowf_beta", "wowfb"),
            new("WoW", "World of Warcraft"),
            new("WoWC", "World of Warcraft Classic", "wow_classic", "wow_classic_era"),
            new("D1", "Diablo", "drtl"),
            new("OSI", "Diablo II: Resurrected"),
            new("D3", "Diablo III", "diablo3"),
            new("Fen", "Diablo IV", "fenris"),
            new("ANBS", "Diablo Immortal"),
            new("WTCG", "Hearthstone", "hs_beta"),
            new("Hero", "Heroes of the Storm", "heroes"),
            new("Pro", "Overwatch", "prometheus"),
            new("S1", "StarCraft"),
            new("S2", "StarCraft II"),
            new("W1", "Warcraft: Orcs & Humans"),
            new("W2", "Warcraft II: Battle.net Edition"),
            new("W1R", "Warcraft I: Remastered"),
            new("W2R", "Warcraft II: Remastered"),
            new("W3", "Warcraft III: Reforged"),
            new("GRY", "Warcraft Rumble", "gryphon"),
            new("RTRO", "Blizzard Arcade Collection"),
            new("AUKS", "Call of Duty"),
            new("VIPR", "Call of Duty: Black Ops 4", "viper"),
            new("BTLR", "Call of Duty: Black Ops 6"),
            new("ZEUS", "Call of Duty: Black Ops Cold War"),
            new("ODIN", "Call of Duty: Modern Warfare"),
            new("NINA", "Call of Duty: Modern Warfare II"),
            new("PNTA", "Call of Duty: Modern Warfare III", "pinta"),
            new("LAZR", "Call of Duty: Modern Warfare 2 Campaign Remastered", "lazarus"),
            new("FORE", "Call of Duty: Vanguard"),
            new("WLBY", "Crash Bandicoot 4: It's About Time"),
            new("AQUA", "Avowed"),
            new("ARIS", "DOOM: The Dark Ages"),
            new("ARK", "The Outer Worlds 2", "arkansas"),
            new("SCOR", "Sea of Thieves", "scorpio"),
            new("LBRA", "Tony Hawk's Pro Skater 3 + 4", "libra"),
            new("LYRA", "The Witcher 3: Wild Hunt"),
        };

        /// <summary>Battle.net's own parts, which are in its records like games.</summary>
        private static readonly HashSet<string> Parts = new(StringComparer.OrdinalIgnoreCase)
            { "agent", "agent_beta", "bna", "bna_dev", "bnet", "battle.net", "catalogs", "bts" };

        internal static Title? TitleOf(string? product) => string.IsNullOrEmpty(product) ? null
            : Titles.FirstOrDefault(title => title.Code.Equals(product, StringComparison.OrdinalIgnoreCase) || title.Products.Contains(product, StringComparer.OrdinalIgnoreCase));

        private static string RecordsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net", "Agent", "product.db");

        /// <param name="known">The codes of the games found last time (see <see cref="Resolve"/>).</param>
        internal static List<Install> Scan(IReadOnlyCollection<WindowsApp> apps, IReadOnlyCollection<string> known)
        {
            List<Product> products;
            try { products = File.Exists(RecordsFile) ? Read(ReadShared(RecordsFile)) : FromWindows(apps); }
            // Battle.net may be writing it just now: the games found before stay until it can be read again (the caller).
            catch (Exception ex) when (known.Count == 0)
            {
                DebugLogger.Log($"[Library] Battle.net's records unreadable, going by Windows' installed apps: {ex.Message}");
                products = FromWindows(apps);
            }
            return Resolve(products, Directory.Exists, known, (id, reason) => LauncherGames.LogOnce("Battle.net", id, reason));
        }

        private static byte[] ReadShared(string path)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length is 0 or > 64 * 1024 * 1024) throw new InvalidDataException($"{file.Length} bytes");
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }

        /// <summary>
        /// The installs in Battle.net's records: field 1, repeated, each with its name (1), what it is of (2), its settings (3:
        /// folder 1, the part of a shared folder 13) and its state (4: base state 1, playable 2). A broken one is left out; a
        /// file that isn't in this format is an exception.
        /// </summary>
        internal static List<Product> Read(ReadOnlyMemory<byte> file)
        {
            var products = new List<Product>();
            foreach (var record in new ProtoFields(file).Parts(1))
            {
                try
                {
                    var fields = new ProtoFields(record);
                    if (fields.Text(1) is not { Length: > 0 } uid) continue;
                    var settings = Inner(fields, 3);
                    var state = Inner(fields, 4) is { } cached ? Inner(cached, 1) : null;
                    // A false one is left out of the file, so a state without it says it can't be played.
                    products.Add(new Product(uid, fields.Text(2), settings?.Text(1), settings?.Text(13), state?.Flag(2)));
                }
                catch (InvalidDataException ex) { LauncherGames.LogOnce("Battle.net", $"record {products.Count + 1}", $"unreadable ({ex.Message})"); }
            }
            return products;

            static ProtoFields? Inner(ProtoFields fields, int field) => fields.Bytes(field) is { } bytes ? new ProtoFields(bytes) : null;
        }

        /// <summary>
        /// The installs in Windows' installed apps: an entry Battle.net made is uninstalled by a command that names it. No
        /// test versions, which are uninstalled under the name of the game itself.
        /// </summary>
        internal static List<Product> FromWindows(IEnumerable<WindowsApp> apps) => apps
            .Where(app => UidOf(app) != null && !new[] { "Test", "Beta" }.Any(end => app.Name?.TrimEnd().EndsWith(end, StringComparison.OrdinalIgnoreCase) == true))
            .Select(app => new Product(UidOf(app)!, null, app.Folder, null, null)).ToList();

        [GeneratedRegex(@"--uid=""?([A-Za-z0-9_]+)", RegexOptions.IgnoreCase)]
        private static partial Regex Uid();

        /// <summary>The install an entry in Windows' installed apps is of, or null when it isn't Battle.net's.</summary>
        internal static string? UidOf(WindowsApp app) =>
            app.Uninstall is { } command && command.Contains("Battle.net", StringComparison.OrdinalIgnoreCase) && Uid().Match(command) is { Success: true } match
                ? match.Groups[1].Value : null;

        /// <summary>
        /// The games that can be listed, each once. One that can't be played yet is still being downloaded and is left out,
        /// unless it was found before (<paramref name="known"/>): then it is being updated.
        /// </summary>
        internal static List<Install> Resolve(IEnumerable<Product> products, Func<string, bool> folderExists, IReadOnlyCollection<string> known, Action<string, string> leftOut)
        {
            var found = new List<Install>();
            // The playable one of two installs under one code (the Classic versions) goes first.
            foreach (var product in products.OrderBy(product => product.Playable == false))
            {
                if (Parts.Contains(product.Uid) || (product.Kind != null && Parts.Contains(product.Kind))) continue;
                if ((TitleOf(product.Uid) ?? TitleOf(product.Kind)) is not { } title) leftOut(product.Uid, "how to start it isn't known");
                else if (LauncherGames.Folder(product.Folder) is not { } folder) leftOut(product.Uid, "no folder");
                else if (product.Playable == false && !known.Contains(title.Code)) leftOut(product.Uid, "not ready to play yet");
                else
                {
                    if (product.Subfolder?.Trim('/', '\\', ' ') is { Length: > 0 } part && LauncherGames.Folder(folder + "\\" + part) is { } own) folder = own;
                    if (!folderExists(folder)) leftOut(product.Uid, "its folder is gone");
                    else if (!found.Any(game => game.Code == title.Code)) found.Add(new Install(title.Code, title.Name, folder));
                }
            }
            return found;
        }

        // ── Starting and uninstalling ───────────────────────────────────────

        /// <summary>What Battle.net is started with to start a game.</summary>
        internal static string Arguments(string code) => $"--exec=\"launch {code}\"";

        [GeneratedRegex(@"--exec=[""']?launch[ +]+([A-Za-z0-9_]+)", RegexOptions.IgnoreCase)]
        private static partial Regex Launch();

        /// <summary>Whether a title added by hand has Battle.net start this game: by its arguments, or by a link that opens the game there.</summary>
        internal static bool Starts(string code, OwnTitle own)
        {
            if (own.Links.Any(link => link.StartsWith("battlenet://", StringComparison.OrdinalIgnoreCase)
                    && link["battlenet://".Length..].TrimEnd('/').Equals(code, StringComparison.OrdinalIgnoreCase))) return true;
            return own.Programs.Any(IsClient) && Launch().Match(own.Arguments) is { Success: true } match
                && match.Groups[1].Value.Equals(code, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whether a program is Battle.net itself.</summary>
        internal static bool IsClient(string program) => program[(program.LastIndexOfAny(['\\', '/']) + 1)..].ToLowerInvariant() is "battle.net.exe" or "battle.net launcher.exe";

        /// <summary>
        /// Blizzard's own uninstaller for a game, from Windows' installed apps: the entry in the game's folder where several
        /// go by its code. It asks before it deletes. Null when there is none.
        /// </summary>
        internal static (string Program, string? Arguments)? Uninstaller(IEnumerable<WindowsApp> apps, string code, string? folder)
        {
            var entry = apps.Where(app => UidOf(app) is { } uid && TitleOf(uid)?.Code == code)
                .OrderByDescending(app => folder != null && LauncherGames.Folder(app.Folder) is { } own
                    && (folder.Equals(own, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault();
            return entry != null && GogInstalls.SplitCommand(entry.Uninstall) is { } command && command.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? command : null;
        }
    }

    /// <summary>What to do while Battle.net comes up.</summary>
    internal enum BattleNetStep { Wait, Send, SendAndWait }

    /// <summary>
    /// When Battle.net, just started, can be asked to start a game: what it is asked before its main window is up it forgets.
    /// Its sign-in window comes first, and stays while it wants the player; it is far narrower than the main one.
    /// </summary>
    internal sealed class BattleNetStart
    {
        /// <summary>How long the main window is left to itself before the game is asked for.</summary>
        internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);
        /// <summary>After this long the game is asked for anyway, once: the main window may be one that isn't recognised.</summary>
        internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);
        /// <summary>The narrowest window taken for the main one, at 100% scaling.</summary>
        internal const int MainWindow = 640;

        private TimeSpan? _upSince;
        private bool _asked;

        /// <param name="at">How long Battle.net has been running.</param>
        /// <param name="width">Its widest window, at 100% scaling; 0 when it has none.</param>
        internal BattleNetStep Look(TimeSpan at, int width)
        {
            if (width >= MainWindow)
            {
                _upSince ??= at;
                return at - _upSince >= Settle ? BattleNetStep.Send : BattleNetStep.Wait;
            }
            _upSince = null;
            if (_asked || at < Patience) return BattleNetStep.Wait;
            _asked = true;
            return BattleNetStep.SendAndWait;
        }
    }
}
