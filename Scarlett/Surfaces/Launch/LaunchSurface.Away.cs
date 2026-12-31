using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Services.Downloads;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The loading screen's buttons (<see cref="ExperimentalFeature.LoadingScreenButtons"/>): B goes Home, and so does going
    /// anywhere else, while the start goes on without the screen; the game's tile on Home says so, brings the screen back
    /// and cancels. Y shows the launcher at any moment. Off, none of this is reached: B cancels.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        /// <summary>How often Home says that X cancels, for those used to B as Cancel.</summary>
        private const int Tells = 3;
        /// <summary>How long a launcher gets to open its window after Y.</summary>
        private static readonly TimeSpan LauncherOpens = TimeSpan.FromSeconds(8);

        /// <summary>What needed the player at the last look while they are away: drawn once the screen shows again.</summary>
        private LaunchPrompt? _awayPrompt;
        /// <summary>The questions of this start a notice told about already.</summary>
        private readonly HashSet<string> _toldAbout = new();
        /// <summary>Y asked a launcher without a window to open one: until when that is waited for.</summary>
        private DateTime? _launcherAsked;
        private string? _launcherName;
        private LoadingKeys? _keys;

        /// <summary>B leaves the start going. Not a stream: it has no tile to come back by.</summary>
        private bool Leaves => _start != null && ExperimentalFeatures.IsOn(ExperimentalFeature.LoadingScreenButtons);

        /// <summary>This start goes on: its loading screen shows, or the player is elsewhere for a while.</summary>
        private bool Goes(OngoingStart start) =>
            _start == start && (start.Away || (_launching && _gamePage.IsOpen && _gamePage.LaunchGame?.Key == start.Game.Key));

        /// <summary>B: Home, on the game's tile, while it goes on starting.</summary>
        private void GoHome()
        {
            if (_start is not { } start) return;
            if (start.Failed)
            {
                // Read, and nothing goes on: the tile is the game's again.
                _start = null;
                _launching = false;
                _host.ShowOnHome(start.Game);
                return;
            }
            Leave(home: true, "the player went Home");
            _host.ShowOnHome(start.Game);
            if (SettingsStore.Data.KeepsStartingTold >= Tells) return;
            SettingsStore.Data.KeepsStartingTold++;
            SettingsStore.Save();
            _host.ShowToast(L10n.Format("0KeepsStartingXCancelsIt", start.Game.Name));
        }

        /// <summary>Scarlett goes to another of its screens while a game starts: the start goes on.</summary>
        public void StepAside()
        {
            if (!_launching || !Leaves) return;
            if (_start is { Failed: true }) (_start, _launching) = (null, false);
            else Leave(home: true, "another screen opens");
        }

        /// <summary>The loading screen goes and the start goes on. A question it shows waits on the tile.</summary>
        private void Leave(bool home, string why)
        {
            if (_start is not { Away: false } start || !Leaves) return;
            DebugLogger.Log($"[Launch] {start.Game.Name}: {why}; it keeps starting");
            var before = _model.Note();
            _awayPrompt = _relayed ?? _pendingWindow;
            string? needs = _asked != null ? AskedBy(start.Game) : _relayed?.Owner;
            _relayed = null;
            _pendingWindow = null;
            _launcherAsked = null;
            HideCard();
            LauncherAway();
            _launching = false;
            _detailsOpen = false;
            ShowDetails();
            _barMotion?.Stop();
            _placement.Leave(home);
            FollowKeys();
            _gamePage.ShowPageAgain();
            _model.Tell(before);
            start.Needs(needs); // seen just now, so nothing is told
            if (_awayPrompt is { } p) _toldAbout.Add(Key(p));
            start.Leave();
            _gamePage.Close();
            if (!home) _host.ShowOnHome(start.Game); // what Scarlett shows when the player comes back to it
        }

        /// <summary>A on the tile, or Play on the game: the loading screen again, on the question if there is one.</summary>
        private void ComeBack()
        {
            var start = _start!;
            DebugLogger.Log($"[Launch] {start.Game.Name}: back to its loading screen");
            var before = _model.Note();
            var waits = _awayPrompt;
            _awayPrompt = null;
            start.ComeBack();
            _launching = true;
            _gamePage.ShowLoadingScreen(home: true, quiet: Quiet);
            ShowTime(start);
            HideCard();
            GpHint.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            GpStageText.Text = _model.Stage;
            if (!Quiet) GpStageBar.Value = _model.Progress;
            _gamePage.Refresh();
            _placement.ComeBack();
            if (_asked != null) DrawAsked();
            else if (waits != null) HandlePrompt(waits);
            RefreshOffer();
            FollowLauncherName();
            _model.Tell(before);
        }

        /// <summary>X on the tile: Scarlett stops following the start. No question first, as nothing is lost yet.</summary>
        public void CancelStart()
        {
            if (_start is not { Away: true } start) return;
            DebugLogger.Log($"[Launch] {start.Game.Name}: cancelled from Home");
            UpdateInstaller.LaunchCancelled();
            _start = null; // the loop, or the question, ends at its next look
            _asked?.Answer.TrySetCanceled();
            _placement.Close();
            start.ComeBack();
            UiSound.Play(Microsoft.UI.Xaml.ElementSoundKind.GoBack);
        }

        /// <summary>Another game starts, or a stream: the start before it isn't followed any more.</summary>
        private void DropStart(Game? next)
        {
            if (_start is not { } start) return;
            DebugLogger.Log($"[Launch] {start.Game.Name}: no longer followed, {next?.Name ?? "a stream"} starts");
            _launchId++; // its loop ends without cleaning up after the new one
            _start = null;
            _monitor = null;
            _asked = null;
            _tickedTo = null;
            _relayed = null;
            _pendingWindow = null;
            _launching = false;
            PowerService.LaunchOver(false);
            CloseLoadingScreen();
            HideCard();
            start.ComeBack();
        }

        private static string AskedBy(Game g) => g.Source == GameSource.Steam ? "Steam" : "Epic Games";

        private static string Key(LaunchPrompt p) => $"{p.Hwnd}{p.Heading}{p.Title}";

        /// <summary>The tile says that the start needs the player, and one notice for each question.</summary>
        private void TellNeeds(OngoingStart start, string? who, string question)
        {
            if (!start.Needs(who) || !_toldAbout.Add(question)) return;
            DebugLogger.Log($"[Launch] {start.Game.Name}: {who} needs the player, who is elsewhere");
            _host.ShowToast(L10n.Format("0NeedsYouBefore1Starts", who, start.Game.Name));
        }

        // ── Y: the launcher ─────────────────────────────────────────────

        /// <summary>Y with nothing on offer: the launcher's window, or its client is asked to open one.</summary>
        private void ShowLauncher()
        {
            if (_start is not { } start) return;
            if (_monitor?.ShownLaunchers.FirstOrDefault() is { } shown)
            {
                if (start.Failed) LaunchMonitor.BringToFront(shown.Hwnd); // nothing covers it any more
                else ShowPendingWindow(shown);
                return;
            }
            // Steam is the only client whose own address for this has been tried.
            if (start.Game.Source != GameSource.Steam || (_asked != null && !start.Failed)) { TellNoLauncher(); return; }
            DebugLogger.Log($"[Launch] {start.Game.Name}: Steam has no window up; asking it to open one");
            if (!start.Failed) _launcherAsked = DateTime.UtcNow + LauncherOpens;
            _ = OpenAsync();

            static async System.Threading.Tasks.Task OpenAsync()
            {
                try { await Windows.System.Launcher.LaunchUriAsync(new Uri("steam://open/main")); }
                catch (Exception ex) { DebugLogger.Log($"[Launch] Steam couldn't be asked for its window: {ex.Message}"); }
            }
        }

        private void TellNoLauncher() => _host.ShowToast(L10n.Get("NoLauncherToShow"));

        /// <summary>The launcher Y shows, by name; null for a start without one.</summary>
        private string? LauncherName => _pendingWindow?.Owner ?? _monitor?.ShownLaunchers.FirstOrDefault()?.Owner
            ?? (_start is { Game.Source: GameSource.Steam } on && (_asked == null || on.Failed) ? "Steam" : null);

        private void FollowLauncherName()
        {
            if (!_launching || LauncherName == _launcherName) return;
            _launcherName = LauncherName;
            _host.RefreshPageHints();
        }

        /// <summary>What B and Y do on the loading screen, for its hints.</summary>
        public void AddHints(List<(string Glyph, string Label)> hints)
        {
            if (Leaves && _launcherName is { } launcher) hints.Add(("Y", L10n.Format("Show0", launcher)));
            if (HasDetails) hints.Add(("\u2261", L10n.Get("Details")));
            if (!Leaves) { hints.Add(("B", L10n.Get(_start is { Failed: true } ? "Back" : "Cancel"))); return; }
            hints.Add(("B", L10n.Get("Home")));
        }

        // ── The keyboard ────────────────────────────────────────────────

        /// <summary>The keys that are the loading screen's now, while they don't reach Scarlett by themselves.</summary>
        private void FollowKeys()
        {
            if (!Leaves || !_launching) { _keys?.Hold(Array.Empty<LoadingKey>()); return; }
            _keys ??= new LoadingKeys(App.MainHwnd, HandleInput);
            var front = LaunchMonitor.Foreground;
            bool arrive = LoadingKeyRules.Arrive(front, _windows.Surface, LaunchMonitor.SameProcess(front, App.MainHwnd));
            _keys.Hold(LoadingKeyRules.For(_placement.Place, arrive, _model.Prompt != null, HasDetails));
        }
    }
}
