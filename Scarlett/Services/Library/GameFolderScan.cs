using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A game found in a folder: the program that starts it and the folder it lives in. <see cref="Folder"/> is null for a
    /// program lying loose in the scanned folder itself, which it shares with other games.
    /// </summary>
    internal sealed record FoundGame(string Name, string Program, string? Folder);

    /// <summary>
    /// Finds the PC games in a folder you pick (Add a game → Scan a folder for games): one entry per game folder, started
    /// with the program that looks most like the game, never its uninstaller, redistributables or crash reporter. It only
    /// reads the names and sizes of files. Free of WinUI so it can be tested on its own.
    /// </summary>
    internal static class GameFolderScan
    {
        /// <summary>How many folders deep games are looked for under the scanned one ("Games\RPG\The Witcher 3").</summary>
        private const int MaxDepth = 4;

        /// <summary>How deep a game's program can be inside its own folder ("Game\Project\Binaries\Win64").</summary>
        private const int MaxProgramDepth = 4;

        /// <summary>Folders that are part of a game, not games: one of these makes the folder it is in the game.</summary>
        private static readonly HashSet<string> GameParts = new(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "bin32", "bin64", "binaries", "win32", "win64", "wingdk", "x64", "x86", "retail", "release", "shipping", "game", "system", "engine",
        };

        /// <summary>Folders that never hold a game's own program.</summary>
        private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
        {
            "_CommonRedist", "CommonRedist", "_Redist", "Redist", "Redistributables", "__Installer", "_Installer", "DirectX", "DotNet",
            "EasyAntiCheat", "BattlEye", "Prerequisites", ".egstore", "Windows", "$Recycle.Bin", "System Volume Information",
        };

        /// <summary>In the name of a program that is never the game.</summary>
        private static readonly string[] NeverTheGame =
        {
            "unins", "install", "vcredist", "vc_redist", "redist", "dxsetup", "dxwebsetup", "directx", "dotnet", "ndp4", "oalinst", "physx",
            "prereq", "crashhandler", "crashreport", "crashpad", "crashsender", "crashdump", "easyanticheat", "beservice", "quicksfv",
            "webhelper", "subprocess", "cefprocess",
        };

        /// <summary>In the name of a program that sits beside the game: only taken when there is nothing better.</summary>
        private static readonly string[] BesideTheGame =
        {
            "launcher", "config", "settings", "server", "editor", "benchmark", "updater", "patcher", "tool", "modkit",
        };

        /// <summary>
        /// A store's own program. The folder it is in is that store's, not a game: of it only Steam's library, which can be
        /// inside (Steam\steamapps), is looked through.
        /// </summary>
        private static readonly HashSet<string> StorePrograms = new(StringComparer.OrdinalIgnoreCase)
        {
            "steam.exe", "EpicGamesLauncher.exe", "GalaxyClient.exe", "EADesktop.exe", "Origin.exe",
            "UbisoftConnect.exe", "upc.exe", "Battle.net.exe", RecompLauncherInstalls.Program,
        };

        /// <summary>
        /// The games in <paramref name="root"/>, by name. A folder with a program in it is one game, and so is one with a
        /// part of a game in it (bin, Binaries, x64 …); other folders are looked through. Programs and shortcuts loose in
        /// the scanned folder are each a game of their own, called what <paramref name="productName"/> says when it knows.
        /// Throws when the folder itself can't be read; folders under it that can't be are passed over. Slow on a big
        /// folder: call off the UI thread.
        /// </summary>
        public static List<FoundGame> Run(string root, Func<string, string?>? productName = null)
        {
            var found = new List<FoundGame>();
            if (IsStore(root))
            {
                VisitSteamLibrary(root, 1, found);
                return Sorted(found);
            }
            // Not through Files and Folders: those hide that the picked folder can't be opened.
            foreach (var path in Directory.GetFiles(root))
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension is not (".exe" or ".lnk") || !CanBeGame(path)) continue;
                string? product = extension == ".exe" ? productName?.Invoke(path)?.Trim() : null;
                found.Add(new FoundGame(string.IsNullOrEmpty(product) ? Path.GetFileNameWithoutExtension(path) : product, path, null));
            }

            // The game's own folder was picked, with its program in bin or the like: that game goes by the folder's name.
            var folders = Folders(root).ToList();
            string rootName = NameOf(root);
            if (rootName.Length > 0 && found.Count == 0
                && Best(rootName, folders.Where(IsGamePart).SelectMany(f => Programs(f, 1))) is string own)
                found.Add(new FoundGame(rootName, own, root));

            foreach (var folder in folders.Where(f => !IsGamePart(f))) Visit(folder, 1, found);
            return Sorted(found);
        }

        private static List<FoundGame> Sorted(List<FoundGame> found) => found.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        /// <summary>
        /// True when the library has this game: one of <paramref name="programs"/> (what games added by hand start with) is
        /// its program or in its folder, or it is inside a store game's folder (<paramref name="installDirs"/>).
        /// </summary>
        public static bool InLibrary(FoundGame game, IEnumerable<string> programs, IEnumerable<string> installDirs) =>
            programs.Any(p => p.Equals(game.Program, StringComparison.OrdinalIgnoreCase) || (game.Folder != null && IsUnder(p, game.Folder)))
            || installDirs.Any(d => IsUnder(game.Program, d));

        private static void Visit(string folder, int depth, List<FoundGame> found)
        {
            if (IsStore(folder))
            {
                VisitSteamLibrary(folder, depth + 1, found);
                return;
            }
            var folders = Folders(folder).ToList();
            if (Files(folder).Any(CanBeGame) || folders.Any(IsGamePart))
            {
                string name = NameOf(folder);
                var programs = Programs(folder, 0).ToList();
                if (programs.Any(p => IsStoreProgram(p.Path))) return; // Epic's is deep in it: Launcher\Portal\Binaries\Win64
                if (Best(name, programs) is string program)
                {
                    found.Add(new FoundGame(name, program, folder));
                    return;
                }
            }
            if (depth >= MaxDepth) return;
            foreach (var child in folders) Visit(child, depth + 1, found);
        }

        private static bool IsStore(string folder) => Files(folder).Any(IsStoreProgram);

        private static bool IsStoreProgram(string file) => StorePrograms.Contains(Path.GetFileName(file));

        private static void VisitSteamLibrary(string store, int depth, List<FoundGame> found)
        {
            string library = Path.Combine(store, "steamapps");
            if (depth <= MaxDepth && Directory.Exists(library)) Visit(library, depth, found);
        }

        /// <summary>
        /// The program that starts the game: not one that sits beside it, then one named after the game, then the one
        /// nearest the top of its folder (Unreal's own program is there, with the real one deep below), then the largest.
        /// </summary>
        private static string? Best(string game, IEnumerable<(string Path, int Depth)> programs) => programs
            .OrderBy(p => Has(p.Path, BesideTheGame) ? 1 : 0)
            .ThenBy(p => NamedAfter(game, Path.GetFileNameWithoutExtension(p.Path)) ? 0 : 1)
            .ThenBy(p => p.Depth)
            .ThenByDescending(p => SizeOf(p.Path))
            .ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Path)
            .FirstOrDefault();

        private static IEnumerable<(string Path, int Depth)> Programs(string folder, int depth)
        {
            foreach (var file in Files(folder).Where(CanBeGame)) yield return (file, depth);
            if (depth >= MaxProgramDepth) yield break;
            foreach (var child in Folders(folder))
                foreach (var program in Programs(child, depth + 1)) yield return program;
        }

        /// <summary>"witcher3" for The Witcher 3, "RDR2" for Red Dead Redemption 2, "Hades" for Hades II.</summary>
        internal static bool NamedAfter(string game, string program)
        {
            string name = Letters(game), exe = Letters(program);
            if (name.Length == 0 || exe.Length < 2) return false;
            if (exe.Length >= 3 && name.Contains(exe, StringComparison.Ordinal)) return true;
            if (name.Length >= 3 && exe.Contains(name, StringComparison.Ordinal)) return true;
            var initials = new StringBuilder();
            foreach (var word in game.Split(new[] { ' ', '-', '_', '.', ':' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string letters = Letters(word);
                if (letters.Length > 0) initials.Append(letters.All(char.IsDigit) ? letters : letters[..1]);
            }
            return initials.Length >= 2 && exe == initials.ToString();
        }

        private static string Letters(string text) => new(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static bool CanBeGame(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            return !Has(file, NeverTheGame) && !name.StartsWith("setup", StringComparison.OrdinalIgnoreCase)
                   && !name.EndsWith("setup", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Has(string file, string[] words)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            return words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsGamePart(string folder) => IsGamePartName(NameOf(folder));

        /// <summary>Whether a folder called this is part of a game, not a game (bin, x64, Binaries).</summary>
        internal static bool IsGamePartName(string name) => GameParts.Contains(name);

        /// <summary>A folder's own name; empty for a drive.</summary>
        private static string NameOf(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

        private static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            string start = folder.Replace('/', '\\').TrimEnd('\\') + "\\";
            return path.Replace('/', '\\').StartsWith(start, StringComparison.OrdinalIgnoreCase);
        }

        private static long SizeOf(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }

        // Links are not followed: one that leads back up would be searched over and over.
        private static readonly EnumerationOptions VisibleFolders = new()
            { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };

        private static readonly EnumerationOptions VisibleFiles = new()
            { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, MatchCasing = MatchCasing.CaseInsensitive };

        private static IEnumerable<string> Folders(string folder)
        {
            try { return Directory.GetDirectories(folder, "*", VisibleFolders).Where(d => !SkippedFolders.Contains(NameOf(d))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        private static IEnumerable<string> Files(string folder)
        {
            try { return Directory.GetFiles(folder, "*.exe", VisibleFiles); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
        }
    }
}
