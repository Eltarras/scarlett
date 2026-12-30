using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Library
{
    internal static partial class GameSources
    {
        /// <summary>
        /// Adds the games of the launchers that are on (<see cref="LauncherGames"/>) to what the stores have. One whose link
        /// nothing opens isn't installed: whatever it left behind couldn't be started. One that fails keeps the games known.
        /// </summary>
        private static List<Game> ScanLaunchers(List<Game> stores, IReadOnlyList<Game> last)
        {
            var all = stores;
            List<WindowsApp>? apps = null;
            foreach (var launcher in LauncherGames.All)
            {
                if (!LauncherGames.IsOn(launcher)) continue;
                try
                {
                    if (WindowsApps.LinkProgram(launcher.Link) == null)
                    {
                        LauncherGames.LogOnce(launcher.Name, "", $"not installed (nothing opens {launcher.Link} links)");
                        continue;
                    }
                    apps ??= WindowsApps.Read();
                    var found = (launcher.Source switch
                    {
                        GameSource.Ubisoft => ScanUbisoft(apps),
                        GameSource.Ea => ScanEa(apps),
                        GameSource.BattleNet => ScanBattleNet(apps, last),
                        GameSource.RecompLauncher => ScanRecompLauncher(),
                        _ => Enumerable.Empty<Game>(),
                    }).ToList();
                    DebugLogger.Log($"[Library] {launcher.Name}: {found.Count} games");
                    all.AddRange(found);
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Library] {launcher.Name} scan failed: {ex.Message}");
                    all.AddRange(last.Where(game => game.Source == launcher.Source));
                }
            }
            var single = LauncherGames.WithoutDoubles(all);
            if (single.Count < all.Count) DebugLogger.Log($"[Library] {all.Count - single.Count} launcher records are of games already listed");
            return single;
        }

        // ── Ubisoft Connect ─────────────────────────────────────────────────

        private static IEnumerable<Game> ScanUbisoft(List<WindowsApp> apps) =>
            UbisoftInstalls.Scan(apps, Directory.Exists).Select(install => new Game
            {
                Key = "ubisoft:" + install.Id,
                Source = GameSource.Ubisoft,
                SourceId = install.Id,
                Name = Clean(install.Name),
                InstallDir = install.Folder,
                LaunchKind = LaunchKind.Uri,
                LaunchTarget = UbisoftInstalls.LaunchLink(install.Id),
                Added = InstalledAt(install.Folder),
            });

        // ── The EA app ──────────────────────────────────────────────────────

        private static IEnumerable<Game> ScanEa(List<WindowsApp> apps) =>
            EaInstalls.Scan(apps).Select(install => new Game
            {
                Key = "ea:" + install.Id,
                Source = GameSource.Ea,
                SourceId = install.Id,
                Name = Clean(install.Name),
                InstallDir = install.Folder,
                LaunchKind = LaunchKind.Uri,
                LaunchTarget = EaInstalls.LaunchLink(install.Id),
                Added = InstalledAt(install.Folder),
            });

        // ── Battle.net ──────────────────────────────────────────────────────

        private static IEnumerable<Game> ScanBattleNet(List<WindowsApp> apps, IReadOnlyList<Game> last)
        {
            if (BattleNetClient.Exe() is not { } exe) return Enumerable.Empty<Game>();
            var known = last.Where(game => game.Source == GameSource.BattleNet).Select(game => game.SourceId).ToHashSet();
            return BattleNetInstalls.Scan(apps, known).Select(install => new Game
            {
                Key = "battlenet:" + install.Code,
                Source = GameSource.BattleNet,
                SourceId = install.Code,
                Name = install.Name,
                InstallDir = install.Folder,
                LaunchKind = LaunchKind.Exe,
                LaunchTarget = exe,
                LaunchArgs = BattleNetInstalls.Arguments(install.Code),
                WorkingDir = Path.GetDirectoryName(exe),
                Added = InstalledAt(install.Folder),
            });
        }

        // ── RecompLauncher ──────────────────────────────────────────────────

        private static IEnumerable<Game> ScanRecompLauncher()
        {
            if (RecompLauncher() is not var (exe, data)) return Enumerable.Empty<Game>();
            return RecompLauncherInstalls.Scan(data).Select(install => new Game
            {
                Key = "recomplauncher:" + install.Id,
                Source = GameSource.RecompLauncher,
                SourceId = install.Id,
                Name = Clean(install.Name),
                OriginalName = install.Original == null ? null : Clean(install.Original),
                InstallDir = install.Folder,
                LaunchKind = LaunchKind.Exe,
                LaunchTarget = exe,
                LaunchArgs = RecompLauncherInstalls.Arguments(install.Id),
                WorkingDir = Path.GetDirectoryName(exe),
                LastPlayed = install.LastPlayed,
                Added = install.Added > 0 ? install.Added : InstalledAt(install.Folder),
                LocalCover = install.Art?.Cover,
                LocalLandscape = install.Art?.Wide,
                LocalHero = install.Art?.Hero,
                LocalLogo = install.Art?.Logo,
            });
        }

        /// <summary>RecompLauncher's program and its data folder, or null when it isn't installed.</summary>
        private static (string Exe, string Data)? RecompLauncher() =>
            WindowsApps.LinkProgram(RecompLauncherInstalls.Link) is { } exe
            && Path.GetFileName(exe).Equals(RecompLauncherInstalls.Program, StringComparison.OrdinalIgnoreCase)
                ? (exe, RecompLauncherInstalls.DataFolder(exe, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), File.Exists)) : null;

        /// <summary>RecompLauncher is on this PC.</summary>
        internal static bool HasRecompLauncher => RecompLauncher() != null;

        /// <summary>
        /// The time played RecompLauncher has for each of its games, by id. Empty while its games aren't listed; null when
        /// its file can't be read just now.
        /// </summary>
        internal static Dictionary<string, long>? RecompLauncherPlaytime()
        {
            if (LauncherGames.Of(GameSource.RecompLauncher) is not { } launcher || !LauncherGames.IsOn(launcher) || RecompLauncher() is not var (_, data)) return new();
            return RecompLauncherInstalls.Playtime(data);
        }

        private static long InstalledAt(string folder) => Directory.Exists(folder) ? ToUnix(Directory.GetCreationTimeUtc(folder)) : 0;
    }
}
