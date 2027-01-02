using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// A start that didn't end with the game: the reason stays on the loading screen with the way to try again, and one that
    /// was cancelled is still watched, as Scarlett can't take back what a store was already asked for.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        /// <summary>How often, and how long, a cancelled start is looked at: seldom, as nobody waits for it.</summary>
        private static readonly TimeSpan LeftEvery = TimeSpan.FromSeconds(3), LeftFor = TimeSpan.FromMinutes(10);

        private (string Key, LaunchMonitor Monitor)? _left;

        /// <summary>The card "X didn't start", with the reason and Try again, until the player answers it or goes.</summary>
        private async void StayWithFailure(Game g, string reason, bool away, LaunchMonitor? monitor)
        {
            // async void: an error escaping here would end the app.
            try
            {
                var start = _start = new OngoingStart(g, () => TimeSpan.Zero) { Failed = true, Stage = reason };
                _monitor = monitor;
                if (away) start.Leave();
                else _launching = true;
                // Away, or with a launcher in front of Scarlett, the card isn't what the player looks at.
                if (away || !LaunchMonitor.SameProcess(LaunchMonitor.Foreground, App.MainHwnd)) _host.ShowToast(reason, NoticeKind.Error);
                string store = g.Source == GameSource.Manual ? "" : L10n.SourceLabel(g);
                var card = new LaunchPromptInfo(true, store, L10n.Format("0DidntStart", g.Name), reason, new[] { L10n.Get("TryAgain") });
                var asking = AskAsync(start, card);
                FollowLauncherName();
                _host.RefreshPageHints();
                bool again = await asking != null;
                if (_monitor == monitor) _monitor = null;
                if (!again) return;
                DebugLogger.Log($"[Launch] {g.Name}: trying again");
                _launching = false;
                _start = null;
                Launch();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Launch] {g.Key}: the reason it didn't start can't be shown: {ex.Message}");
                _launching = false;
                _start?.ComeBack();
                _start = null;
                if (_gamePage.IsOpen) _gamePage.ShowPageAgain();
            }
        }

        /// <summary>The start of this game that was cancelled, when something of the game runs already: it is followed on.</summary>
        private LaunchMonitor? TakeLeft(Game g)
        {
            if (_left is not { } left || left.Key != g.Key) return null;
            _left = null;
            if (left.Monitor.GameProcesses.Count == 0) return null;
            DebugLogger.Log($"[Launch] {g.Name}: the start cancelled before goes on; following that one");
            return left.Monitor;
        }

        /// <summary>
        /// Looks now and then whether a cancelled game comes up all the same. Then the player is told, and it counts as
        /// running: its menu works in it, and closing it leads back to Home.
        /// </summary>
        private async void WatchLeft(Game g, LaunchMonitor monitor)
        {
            _left = (g.Key, monitor);
            bool Mine() => _left?.Monitor == monitor;
            try
            {
                var until = DateTime.UtcNow + LeftFor;
                while (DateTime.UtcNow < until)
                {
                    await Task.Delay(LeftEvery);
                    if (!Mine()) return;
                    var stage = await Task.Run(monitor.Poll);
                    if (!Mine() || stage.Failure != null) return;
                    if (stage.GameWindow == IntPtr.Zero) continue;
                    StartedAnyway(g, monitor, stage.GameWindow);
                    return;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Launch] {g.Name} was cancelled and can't be watched: {ex.Message}"); }
            finally { if (Mine()) _left = null; }
        }

        private void StartedAnyway(Game g, LaunchMonitor monitor, IntPtr window)
        {
            var front = LaunchMonitor.Foreground;
            bool inIt = monitor.IsGames(front);
            DebugLogger.Log($"[Launch] {g.Name} started although it was cancelled (in front: {inIt})");
            NoteProgram(g, monitor.GameProgram);
            ReturnHomeWhenClosed(monitor, g, _launchId, playerIn: inIt);
            string said = L10n.Format("0StartedAnyway", g.Name);
            // Another start's loading screen, a game, another program or Scarlett's window has the screen: only told.
            if (WindowMode.Active || _start != null || _launching || inIt || _host.MenuOverGame || !LaunchMonitor.SameProcess(front, App.MainHwnd)) { _host.ShowToast(said); return; }
            _host.Offer(said, L10n.Get("StartedAnywayText"),
                (L10n.Get("Play"), () => LaunchMonitor.BringToFront(window)),
                (L10n.Get("CloseGame"), async () =>
                {
                    if (!await GameSession.ForceClose(g)) _host.ShowToast(L10n.Format("WindowsDidntLetScarlettClose0", g.Name), NoticeKind.Error);
                }));
        }
    }
}
