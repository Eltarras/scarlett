using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    // Scan a folder for games: pick a folder with the controller, then add the games found in it, all at once or one by one.
    internal sealed partial class AddGamePanels
    {
        /// <summary>Pick the folder to scan. Its results open on top, so B there comes back to choose another.</summary>
        private void OpenFolderScan() =>
            BrowseForFile(L10n.Get("ScanFolderForGames"), L10n.Get("ScanFolderForGamesChoose"), _ => false, (_, _) => { },
                pickHint: L10n.Get("Open"),
                folderRow: (folder, _) => new PadRow
                {
                    Label = L10n.Get("ScanThisFolder"), Glyph = "\uE721", Detail = folder, OpensPage = _settings.Active != null,
                    Invoke = () => OpenFoundGames(folder),
                });

        /// <summary>The games in a folder. A adds one and stays in the list; "Add all" takes every one that isn't in the library.</summary>
        private void OpenFoundGames(string folder)
        {
            bool inSettings = _settings.Active != null;
            string title = L10n.Get("ScanFolderForGames");
            var p = new PadPanel(PanelSide.Full, title, folder, settingsRows: inSettings);
            p.SetHints(("A", L10n.Get("AddToLibrary")), ("B", L10n.Get("Back")));
            // Its own name in the path over the page: the folder browser it opened from has the title already.
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
            _settings.OpenPage(p, name.Length > 0 ? name : folder, folder);
            Search();

            void Search()
            {
                p.List.SetRows(new[] { new PadRow { Label = L10n.Get("LookingForGamesInFolder"), Enabled = false } });
                _ = Task.Run(() => GameFolderScan.Run(folder, ProductName)).ContinueWith(t => _dispatcher.TryEnqueue(() =>
                {
                    if (t.IsFaulted)
                    {
                        DebugLogger.Log($"[Manual] folder scan failed: {t.Exception?.GetBaseException().Message}");
                        p.List.SetRows(new[] { new PadRow { Label = L10n.Get("EmulatedSearchFailed"), Glyph = "\uE72C", Invoke = Search } });
                        return;
                    }
                    DebugLogger.Log($"[Manual] folder scan found {t.Result.Count} games");
                    Fill(t.Result, -1);
                }), TaskScheduler.Default);
            }

            void Fill(List<FoundGame> games, int focus)
            {
                if (games.Count == 0)
                {
                    p.List.SetRows(new[] { new PadRow { Label = L10n.Get("NoGamesFoundInFolder"), Detail = L10n.Get("NoGamesFoundInFolderDescription"), Enabled = false } });
                    return;
                }
                var programs = ManualLibrary.Entries.Where(e => e.LaunchKind == LaunchKind.Exe).Select(e => e.LaunchTarget).ToList();
                var installDirs = LibraryService.Games.Concat(LibraryService.Apps).Where(g => g.Source != GameSource.Manual && !string.IsNullOrEmpty(g.InstallDir))
                    .Select(g => g.InstallDir!).ToList();
                var addable = games.Where(g => !GameFolderScan.InLibrary(g, programs, installDirs)).ToList();
                var rows = new List<PadRow>();
                if (addable.Count > 1)
                    rows.Add(new PadRow
                    {
                        Label = L10n.Format("AddAllEmulatedGames", addable.Count), Glyph = "\uE710",
                        Invoke = () => { AddFoundGames(addable); Fill(games, p.List.Index); },
                    });
                rows.Add(PadRow.Section(L10n.Format("EmulatedGamesFound", games.Count)));
                foreach (var game in games)
                {
                    bool added = !addable.Contains(game);
                    rows.Add(new PadRow
                    {
                        Label = game.Name, Detail = added ? L10n.Get("AlreadyInYourLibrary") : Path.GetRelativePath(folder, game.Program),
                        PreviewDetail = game.Program, Glyph = added ? "\uE73E" : "\uE7FC", IconOf = game.Program, Enabled = !added,
                        Invoke = () => { AddFoundGames(new[] { game }); Fill(games, p.List.Index); },
                    });
                }
                // Opens on "Add all" when there is one. An added game's row can't be picked any more, so focus goes to the next.
                p.List.SetRows(rows, Math.Clamp(focus, addable.Count > 1 ? 0 : Math.Min(1, rows.Count - 1), rows.Count - 1));
            }
        }

        private static string? ProductName(string program)
        {
            try { return FileVersionInfo.GetVersionInfo(program).ProductName; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        private void AddFoundGames(IReadOnlyCollection<FoundGame> games)
        {
            // A theme preview adds nothing to the library (docs/theme-packages.md, section 4).
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            LibraryService.AddManualGames(games);
            // Show them where they landed the next time the Library is in view.
            _librarySurface.ShowNext(LibraryViewModel.Installed);
            _host.ShowToast(games.Count == 1 ? L10n.Format("Added0To1", games.First().Name, L10n.Get("Games")) : L10n.Format("AddedCountToLibrary", games.Count));
        }
    }
}
