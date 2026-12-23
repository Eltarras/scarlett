using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Updates;
using Scarlett.Surfaces;
using Scarlett.Surfaces.Themes;

namespace Scarlett.Pages
{
    // Games' updates (GameUpdates) started, skipped and stopped from any screen, and the screens that follow them.
    public sealed partial class ShellPage
    {
        /// <summary>An update was found, skipped or installed: the Library's list and marks, the game page and Home's button follow.</summary>
        private void OnGameUpdatesChanged()
        {
            _librarySurface.UpdatesChanged();
            _homeSurface.UpdatePlayButton();
            _gamePage.Refresh();
        }

        /// <summary>
        /// Update: at once when the game is closed. One that runs or is suspended is closed first, on yes, as its unsaved
        /// progress goes. Pressed again while the update is in the downloads, it asks to stop it.
        /// </summary>
        void IShellHost.UpdateGame(Game game)
        {
            if (ThemePreview.Holds(PreviewGate.Install)) return;
            if (GameUpdates.Job(game) is { } going)
            {
                StopUpdate(going);
                return;
            }
            if (!GameUpdates.IsOpen(game.Key))
            {
                StartUpdate(game);
                return;
            }
            Confirm(PanelSide.Full, L10n.Format("Close0AndUpdateIt", game.Name), L10n.Get("CloseAndUpdate"), async () =>
            {
                if (GameUpdates.IsOpen(game.Key) && !await SteamAccountSwitch.CloseAsync(game))
                {
                    ShowToast(L10n.Format("WindowsDidntLetScarlettClose0", game.Name), NoticeKind.Error);
                    return;
                }
                StartUpdate(game);
            });
        }

        private void StartUpdate(Game game)
        {
            GameUpdates.Start(game);
            ShowToast(L10n.Format("Updating0Started", game.Name));
        }

        /// <summary>Skips this version of the game's update; says that its store may still install it.</summary>
        void IShellHost.SkipUpdate(Game game)
        {
            if (ThemePreview.Holds(PreviewGate.Install) || GameUpdates.Job(game) != null
                || GameUpdates.For(game) is not { Phase: not GameUpdatePhase.Interrupted }) return;
            GameUpdates.Skip(game);
            ShowToast(game.Source switch
            {
                GameSource.Steam => L10n.Format("UpdateSkipped0MayInstallIt", "Steam"),
                GameSource.Xbox => L10n.Format("UpdateSkipped0MayInstallIt", "Windows"),
                _ => L10n.Get("UpdateSkipped"),
            });
        }

        void IShellHost.StopUpdate(DownloadJob job) => StopUpdate(job);

        /// <summary>Stops an update. One that hasn't begun just leaves the queue; one under way is asked about first.</summary>
        private void StopUpdate(DownloadJob job)
        {
            if (ThemePreview.Holds(PreviewGate.Install)) return;
            if (!job.Begun)
            {
                DownloadManager.Cancel(job);
                return;
            }
            string question = L10n.Format(job.Source switch
            {
                GameSource.Epic => "StopUpdating0EpicGame",
                GameSource.Steam => "StopUpdating0SteamGame",
                _ => "StopUpdating0",
            }, job.Title);
            Confirm(PanelSide.Right, question, L10n.Get("StopUpdate"), () => DownloadManager.Cancel(job));
        }
    }
}
