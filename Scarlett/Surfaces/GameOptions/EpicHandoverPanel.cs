using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The pages about a game that only Epic's launcher can start (<see cref="EpicHandovers"/>): why Play does nothing yet,
    /// handing the game over and what to press in Epic's launcher then, and, for one that isn't installed, having Epic's
    /// launcher install it. Scarlett stays open behind the launcher, as it does for a store page.
    /// </summary>
    internal static class EpicHandoverPanel
    {
        private static bool _looking;

        /// <summary>From Play and from ≡ Options: the page for how the game stands with Epic now.</summary>
        public static async void Open(IShellHost host, Game game)
        {
            // async void: an error escaping here would end the app. Log it and stay up.
            if (_looking || ThemePreview.Holds(PreviewGate.Install)) return;
            _looking = true;
            try
            {
                var stage = await Task.Run(() => EpicHandovers.Look(game));
                DebugLogger.Log($"[Epic] {game.Key} stands at {stage}");
                Show(host, game, stage);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] {game.Key}: looking at Epic's list failed: {ex.GetType().Name} {ex.Message}");
                host.ShowToast(L10n.Get("EpicListUnreadable"), NoticeKind.Error);
            }
            finally { _looking = false; }
        }

        private static void Show(IShellHost host, Game game, EpicHandovers.Stage stage)
        {
            switch (stage)
            {
                case EpicHandovers.Stage.EpicHasIt:
                    // Its list changed since the last look through the stores.
                    host.CloseAllPanels();
                    host.ShowToast(L10n.Format("Epic0IsReady", game.Name));
                    _ = LibraryService.ForceRefreshAsync();
                    break;
                case EpicHandovers.Stage.Offer:
                    Panel(host, game.Name, L10n.Format("EpicHandoverWhy0", game.Name),
                        new PadRow { Label = L10n.Get("HandOverToEpic"), Detail = L10n.Get("HandOverToEpicDetail"), Glyph = "\uE8AB", Invoke = () => HandOver(host, game) });
                    break;
                case EpicHandovers.Stage.Waiting:
                    Panel(host, game.Name, L10n.Format("EpicHandoverSteps0", game.Name),
                        OpenRow(host, "OpenEpicSettings", EpicHandovers.SettingsLink),
                        new PadRow { Label = L10n.Get("TakeItBack"), Detail = L10n.Get("TakeItBackDetail"), Glyph = "\uE7A7", Invoke = () => TakeBack(host, game) });
                    break;
                case EpicHandovers.Stage.EpicUnfinished:
                    Panel(host, game.Name, L10n.Format("EpicUnfinished0", game.Name), OpenRow(host, "OpenEpicLauncher", EpicHandovers.LauncherLink));
                    break;
                case EpicHandovers.Stage.NoLauncher:
                    Panel(host, game.Name, L10n.Format("EpicLauncherMissing0", game.Name));
                    break;
                case EpicHandovers.Stage.LauncherNotReady:
                    Panel(host, game.Name, L10n.Format("EpicLauncherNotReady0", game.Name), OpenRow(host, "OpenEpicLauncher", EpicHandovers.LauncherLink));
                    break;
            }
        }

        private static bool _handing;

        private static async void HandOver(IShellHost host, Game game)
        {
            if (_handing) return;
            _handing = true;
            try
            {
                if (DownloadManager.Jobs.Any(j => j.Active && j.Source == GameSource.Epic && j.Item.Id == game.SourceId))
                {
                    host.ShowToast(L10n.Format("0IsStillUpdating", game.Name), NoticeKind.Error);
                    return;
                }
                switch (await EpicHandovers.HandOverAsync(game))
                {
                    case EpicHandover.Refusal.None:
                        _ = Services.Updates.GameUpdates.RefreshAsync(); // its updates are left to Epic from here
                        host.CloseAllPanels();
                        Show(host, game, EpicHandovers.Stage.Waiting);
                        break;
                    case EpicHandover.Refusal.EpicHasRecord:
                        host.CloseAllPanels();
                        Show(host, game, EpicHandovers.Stage.EpicUnfinished);
                        break;
                    case EpicHandover.Refusal.NotWhole:
                        host.ShowToast(L10n.Format("EpicHandoverNotWhole0", game.Name), NoticeKind.Error);
                        break;
                    default:
                        host.ShowToast(L10n.Format("EpicHandoverNoRecord0", game.Name), NoticeKind.Error);
                        break;
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] {game.Key} wasn't handed over: {ex.GetType().Name} {ex.Message}");
                host.ShowToast(L10n.Format("EpicHandoverFailed0", game.Name), NoticeKind.Error);
            }
            finally { _handing = false; }
        }

        private static async void TakeBack(IShellHost host, Game game)
        {
            try
            {
                bool gone = await EpicHandovers.TakeBackAsync(game.SourceId);
                _ = Services.Updates.GameUpdates.RefreshAsync();
                host.CloseAllPanels();
                if (gone) host.ShowToast(L10n.Format("EpicTakenBack0", game.Name));
                else host.ShowToast(L10n.Get("EpicRecordStays"), NoticeKind.Error);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] {game.Key} wasn't taken back: {ex.GetType().Name} {ex.Message}");
                host.ShowToast(L10n.Get("EpicListUnreadable"), NoticeKind.Error);
            }
        }

        /// <summary>A game that isn't installed: has Epic's launcher install it, or shows the launcher when it is doing that.</summary>
        public static void OfferInstall(IShellHost host, StoreItem item)
        {
            if (!EpicHandovers.LauncherInstalled)
            {
                Panel(host, item.Title, L10n.Format("EpicLauncherMissing0", item.Title));
                return;
            }
            if (EpicHandovers.EpicInstalls(item))
            {
                OpenLink(host, EpicHandovers.LauncherLink);
                return;
            }
            Panel(host, item.Title, L10n.Format("EpicInstallThere0", item.Title), OpenRow(host, "InstallWithEpic", EpicHandovers.InstallLink(item)));
        }

        /// <summary>Uninstalling a game Epic has: its launcher asks, and does it.</summary>
        public static void Uninstall(IShellHost host, Game game)
        {
            OpenLink(host, EpicHandovers.UninstallLink(game));
            host.ShowToast(L10n.Format("EpicUninstallThere0", game.Name));
        }

        private static void Panel(IShellHost host, string name, string text, params PadRow[] rows)
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("EpicGamesLauncher"), name)
            {
                Extra = new TextBlock
                {
                    Text = text,
                    FontSize = TypeRamp.Subtitle,
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Margin = new Thickness(16, 0, 16, 20),
                },
            };
            var all = new List<PadRow>(rows) { new() { Label = L10n.Get("Close"), Glyph = "\uE711", Invoke = () => panel.Back?.Invoke() } };
            panel.List.SetRows(all, 0);
            panel.List.HoldTaps();
            host.OpenPanel(panel);
        }

        private static PadRow OpenRow(IShellHost host, string label, string link) => new()
        {
            Label = L10n.Get(label),
            Glyph = "\uE8A7",
            Invoke = () => OpenLink(host, link),
        };

        private static async void OpenLink(IShellHost host, string link)
        {
            try
            {
                if (ThemePreview.Holds(PreviewGate.LeaveScarlett)) return;
                PreloadLaunchers.PlayerOpens();
                bool opened = EpicHandovers.LauncherInstalled && await Launcher.LaunchUriAsync(new Uri(link));
                DebugLogger.Log($"[Epic] {(opened ? "opened" : "didn't open")} {link}");
                if (!opened) host.ShowToast(L10n.Format("CouldnTOpen0", "Epic Games"), NoticeKind.Error);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] opening {link} failed: {ex.GetType().Name} {ex.Message}");
                host.ShowToast(L10n.Format("CouldnTOpen0", "Epic Games"), NoticeKind.Error);
            }
        }
    }
}
