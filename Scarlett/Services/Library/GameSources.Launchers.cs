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

        private static long InstalledAt(string folder) => Directory.Exists(folder) ? ToUnix(Directory.GetCreationTimeUtc(folder)) : 0;
    }
}
