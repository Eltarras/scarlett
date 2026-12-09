using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Scarlett.Pages
{
    // ≡ Options' rows (game.action): Scarlett's own, registered at startup, and the details under them.
    public sealed partial class ShellPage
    {
        /// <summary>
        /// The built-in rows of ≡ Options (game.action), top to bottom a hundred apart, so a plugin's can go between two: a
        /// library game's, then a store game's. Each shows only where it applies, and what it does stays in the shell
        /// (ShellPage.Panels.cs and the other partials). Called by the constructor.
        /// </summary>
        private void RegisterGameActions()
        {
            // A game of the library.
            AddGameAction("play", 0, null, g => new PadRow { Label = g.IsApp ? L10n.Get("Open") : L10n.Get("Play"), Glyph = "\uE768", Invoke = () => { CloseAllPanels(); if (_gamePage.LaunchGame == g) ConfirmLaunch(); else _gamePage.OpenGame(g); } });
            AddGameAction("power", 100, g => PowerService.Supported && !g.IsApp, g => new PadRow
            {
                Label = PowerService.ScarlettControl ? L10n.Get("PowerLimits") : L10n.Get("PerformanceMode"),
                Detail = L10n.Get("OnBatteryPluggedAppliedAutomaticallyWhile"),
                Glyph = "",
                Value = () => PowerService.Summary(g),
                Invoke = () => OpenGamePower(g),
            });
            // Desktop controls in place of the game's own controls: for a browser added to the Games tab, so Quick Resume can
            // switch to it. Apps have them on already (and off from the layout card).
            AddGameAction("desktopControls", 200, g => !g.IsApp, DesktopInGameRow);
            // Apps get no game art.
            AddGameAction("artwork", 300, g => !g.IsApp, g => new PadRow { Label = L10n.Get("ChangeArtwork"), Detail = L10n.Get("PickCoverTileBannerOrLogo"), Glyph = "", Invoke = () => OpenArtMenu(g) });
            AddGameAction("details", 350, g => !g.IsApp, g => new PadRow { Label = L10n.Get("GameDetails"), Detail = L10n.Get("GameDetailsDescription"), Glyph = "\uE946", Invoke = () => OpenDetailsMenu(g) });
            AddGameAction("launchOptions", 400, g => GameLaunchOptions.Supports(g) || GameLaunchOptions.Get(g) != null, g => new PadRow
            {
                Label = L10n.Get("LaunchOptions"),
                Detail = L10n.Get("LaunchOptionsDescription"),
                Glyph = "",
                Value = () => GameLaunchOptions.Get(g) ?? L10n.Get("UseDefault"),
                Invoke = () => EditLaunchOptions(g),
            });
            AddGameAction("rename", 500, null, g => new PadRow
            {
                Label = L10n.Get("Rename"),
                Detail = GameNames.IsRenamed(g) ? L10n.Format("StoreName0", g.StoreName ?? g.Name) : L10n.Get("ChooseTheNameScarlettShows"),
                Glyph = "",
                Invoke = () => OpenRename(g),
            });
            // One added by hand starts whatever was picked for it; picking again keeps the entry (name, art, play time).
            AddGameAction("changeProgram", 550, g => g.Source == GameSource.Manual, g => new PadRow
            {
                Label = L10n.Get("ChangeProgram"),
                Detail = g.LaunchKind == LaunchKind.Exe ? g.LaunchTarget : L10n.Get("ChangeProgramDescription"),
                Glyph = "\uE8E5",
                Invoke = () => { CloseAllPanels(); OpenAddPicker(g.IsApp, g); },
            });
            AddGameAction("hide", 600, null, g =>
            {
                bool isHidden = LibraryService.IsHidden(g);
                return new PadRow
                {
                    Label = isHidden ? L10n.Get("ShowInLibrary") : L10n.Get("Hide"),
                    Detail = isHidden ? L10n.Get("BackOnHomeAndInTheLibrary") : L10n.Get("HidesItFromHomeAndTheLibrary"),
                    Glyph = isHidden ? "" : "",
                    Invoke = () => SetHidden(g, !isHidden),
                };
            });
            AddGameAction("achievements", 700, g => !g.IsApp && PlayStats.AchievementSummary(g) != null, g =>
            {
                var earned = PlayStats.AchievementSummary(g)!.Value;
                return new PadRow { Label = L10n.Get("Achievements"), Detail = L10n.Format("AchievementsSummary", earned.Unlocked, earned.Total), Glyph = "", Invoke = () => OpenAchievements(g) };
            });
            AddGameAction("refreshArtwork", 800, g => !g.IsApp, g => new PadRow { Label = L10n.Get("RefreshArtwork"), Detail = L10n.Get("FetchArtAgainYourPicksAreKept"), Glyph = "", Invoke = () => { CloseAllPanels(); RefreshArt(g); } });
            AddGameAction("installFolder", 900, g => g.InstallDir != null && Directory.Exists(g.InstallDir), g => new PadRow { Label = L10n.Get("ShowInstallFolder"), Detail = g.InstallDir, Glyph = "\uE838", Invoke = () => { CloseAllPanels(); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{g.InstallDir}\"") { UseShellExecute = true }); } });
            AddGameAction("remove", 1000, g => g.Source is GameSource.Manual or GameSource.Emulated, g => new PadRow { Label = L10n.Get("RemoveFromLibrary"), Glyph = "\uE74D", Invoke = () => Confirm(PanelSide.Right, L10n.Format("Remove0", g.Name), L10n.Get("Remove"), () => { LibraryService.RemoveManual(g); ShowToast(L10n.Format("Removed0", g.Name)); }) });
            AddGameAction("uninstall", 1100, Uninstaller.CanUninstall, g => new PadRow
            {
                Label = L10n.Get("Uninstall"),
                Detail = L10n.Get("DeletesTheGameFromThisDevice"),
                Glyph = "",
                Invoke = () => Confirm(PanelSide.Right, L10n.Format("Uninstall0", g.Name), L10n.Get("Uninstall"), () => UninstallGame(g)),
            });

            // A game of a store: play the copy installed, follow its download, or get it.
            AddStoreAction("playInstalled", 0, t => t.Installed != null, t => new PadRow { Label = L10n.Get("Play"), Glyph = "", Invoke = () => { CloseAllPanels(); _gamePage.OpenGame(t.Installed!); } });
            AddStoreAction("downloadStatus", 100, t => t.Installed == null && t.Job is { Active: true }, t => new PadRow { Label = L10n.Get("Status"), Value = () => t.Job!.Status });
            AddStoreAction("pauseDownload", 200, t => t.Installed == null && t.Job is { Active: true, CanPause: true }, t =>
            {
                var job = t.Job!;
                return new PadRow
                {
                    Label = L10n.Get(job.State == DownloadState.Paused ? "ResumeDownload" : "PauseDownload"),
                    Glyph = job.State == DownloadState.Paused ? "" : "",
                    Invoke = () => { if (job.State == DownloadState.Paused) DownloadManager.Resume(job); else DownloadManager.Pause(job); CloseAllPanels(); },
                };
            });
            AddStoreAction("cancelDownload", 300, t => t.Installed == null && t.Job is { Active: true }, t => new PadRow { Label = L10n.Get("CancelDownload"), Glyph = "", Invoke = () => Confirm(PanelSide.Right, L10n.Format("CancelDownloading0", t.Item!.Title), L10n.Get("CancelDownload"), () => DownloadManager.Cancel(t.Job!)) });
            AddStoreAction("install", 400, t => t.Installed == null && t.Job is not { Active: true }, t => new PadRow { Label = L10n.Get("DownloadAndInstall"), Detail = L10n.Get("InstallsHereInScarlett"), Glyph = "", Invoke = () => { CloseAllPanels(); _ = GetStoreItemAsync(t.Item!); } });
        }

        /// <summary>A row of ≡ Options for a game of the library, where <paramref name="applies"/> (always, when null).</summary>
        private void AddGameAction(string id, int order, Func<Game, bool>? applies, Func<Game, PadRow> row) =>
            _contributions.Add(ShellContributions.GameActions, id, new GameAction(t => row(t.Game!)), order,
                t => t.Game is { } g && (applies == null || applies(g)));

        /// <summary>A row of ≡ Options for a game of a store, where <paramref name="applies"/>.</summary>
        private void AddStoreAction(string id, int order, Func<GameActionTarget, bool> applies, Func<GameActionTarget, PadRow> row) =>
            _contributions.Add(ShellContributions.GameActions, id, new GameAction(row), order, t => t.Item != null && applies(t));

        /// <summary>≡ Options' Details, under its rows: where the game is from and, for a library game, when and how long it was played.</summary>
        private static IEnumerable<PadRow> OptionsDetails(GameActionTarget target)
        {
            yield return PadRow.Section(L10n.Get("Details"));
            if (target.Game is { } g)
            {
                yield return new PadRow { Label = L10n.Get("Source"), Value = () => L10n.SourceLabel(g), Enabled = true };
                if (g.Source == GameSource.Emulated)
                {
                    yield return new PadRow { Label = L10n.Get("Platform"), Value = () => EmuPlatforms.Get(g.Platform).Name };
                    yield return new PadRow { Label = L10n.Get("Emulator"), Value = () => EmulatedLibrary.Describe(g), Detail = g.SourceId, PreviewDetail = g.SourceId };
                }
                yield return new PadRow { Label = L10n.Get("LastPlayed"), Value = () => g.LastPlayed > 0 ? Ago(g.LastPlayed) : L10n.Get("Never") };
                if (!g.IsApp) yield return new PadRow { Label = L10n.Get("TimePlayed"), Value = () => PlayStats.Describe(g) ?? L10n.Get("NoneRecorded") };
            }
            else if (target.Item is { } s)
                yield return new PadRow { Label = L10n.Get("Store"), Value = () => s.Source == GameSource.Xbox ? "Xbox / Game Pass" : s.Source.ToString() };
        }
    }
}
