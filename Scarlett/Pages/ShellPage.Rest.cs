using Microsoft.UI.Dispatching;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Surfaces;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // Rest while playing (Settings → In game, experimental, off by default). Once a game has been in front with Scarlett
    // behind it for 30 s (RestRules), Home, the game page and Friends let go of their pictures, as the Library, Game Pass
    // and the Store already do when Scarlett leaves the front; a moment later Scarlett collects its garbage and gives
    // Windows back the memory it isn't using (EmptyWorkingSet), once per stay. Nothing stops: the controller, power,
    // sleep, the overlay, the frame limiter and Quick Resume run as before. What Quick access and the in-game menu draw
    // (their panels, Quick Resume's clips and card art) is kept, so they open as quickly beside the game; trimmed pages
    // come back from memory as they are used. With the setting off, nothing here runs.
    public sealed partial class ShellPage
    {
        private readonly RestRules _rest = new();
        // Every RestRules.LookEveryMs while the count runs, stopped otherwise: Scarlett's own clock is stopped behind a game.
        private DispatcherQueueTimer? _restClock;
        private volatile bool _restScreenOff;

        /// <summary>The compositor drops a picture's surfaces some frames after XAML lets go of it: the trim waits that long.</summary>
        private const int RestTrimAfterMs = 2000;

        /// <summary>What is on screen may have changed (RefreshPresentation, the clock, the game recognised): rests when it is time.</summary>
        private void LookToRest()
        {
            if (!SettingsStore.Data.RestWhilePlaying || _inputHeld)
            {
                _restClock?.Stop();
                return;
            }
            var clock = _restClock ?? WatchToRest();
            bool rest = _rest.Look(Environment.TickCount64, RestNow());
            if (!_rest.Counting) clock.Stop();
            else if (!clock.IsRunning) clock.Start();
            if (rest) Rest();
        }

        /// <summary>The clock, and what else to look on, from the first look with the setting on; released with the page.</summary>
        private DispatcherQueueTimer WatchToRest()
        {
            var clock = _restClock = DispatcherQueue.CreateTimer();
            clock.Interval = TimeSpan.FromMilliseconds(RestRules.LookEveryMs);
            clock.Tick += (_, _) => LookToRest();
            Lifetime.Defer(clock.Stop, "Rest while playing's clock");
            // The game in front can be recognised a moment after Scarlett left the front.
            Action recognised = () => DispatcherQueue.TryEnqueue(LookToRest);
            Lifetime.On(() => PowerService.Changed += recognised, () => PowerService.Changed -= recognised, "PowerService.Changed (rest)");
            Action<bool> display = on => _restScreenOff = !on;
            Lifetime.On(() => OverlayService.DisplayChanged += display, () => OverlayService.DisplayChanged -= display, "OverlayService.DisplayChanged (rest)");
            return clock;
        }

        private RestMoment RestNow()
        {
            bool over = GameMenuOverGame || QuickMenuOpen || _launch.LoadingOverGame;
            int pid = GameSession.ForegroundProcessId; // the game under Quick access while it is open
            return new RestMoment(
                ScarlettInFront: LauncherIsActive && !over,
                GameInFront: pid != Environment.ProcessId && PowerService.IsRunningGameProcess(pid),
                DrawnOverGame: over,
                Asleep: Services.Sleep.SleepCoordinator.Active || _restScreenOff,
                Held: Surfaces.Themes.ThemeChange.TrialOn || SafeStart.Active);
        }

        /// <summary>
        /// The pictures go now, on the UI thread; the collection and the trim follow on a pool thread unless Scarlett is
        /// back in front, or draws over the game, by then: the trim would take what it just drew back out of memory.
        /// </summary>
        private async void Rest()
        {
            try
            {
                long before = Environment.WorkingSet;
                int stay = _rest.Stay;
                _homeSurface.ReleaseArt();
                _gamePage.ReleaseArt();
                foreach (var tab in _tabs)
                    if (tab.Value.Surface is FriendsSurface friends) friends.ReleaseArt();
                SharedImages.Clear(); // the cover grids' kept pictures; the grids let go of their own as Scarlett left the front
                await Task.Delay(RestTrimAfterMs);
                if (Lifetime.Disposed || stay != _rest.Stay || RestNow() is { ScarlettInFront: true } or { DrawnOverGame: true })
                {
                    DebugLogger.Log("[Rest] pictures let go; no trim: Scarlett was back in front or over the game");
                    return;
                }
                var (collectMs, after) = await Task.Run(TrimForRest);
                DebugLogger.Log(FormattableString.Invariant(
                    $"[Rest] {PowerService.ForegroundGame?.Name ?? "a game"} in front: pictures let go and memory trimmed, working set {before / 1048576} MB -> {after / 1048576} MB (collection {collectMs:F0} ms)"));
            }
            catch (Exception ex) { DebugLogger.Log($"[Rest] failed: {ex.Message}"); }
        }

        /// <summary>One full collection, then the working set emptied. A pool thread.</summary>
        private static (double CollectMs, long After) TrimForRest()
        {
            long t = Stopwatch.GetTimestamp();
            // Not compacting: a blocking collection stops every managed thread while the game runs (the controller's, the
            // overlay's, the keyboard hook's), and moving the heap would make that pause longer. The trim below takes the
            // freed pages out of memory either way; compacting would only lower the commit as well.
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
            GC.WaitForPendingFinalizers(); // the pictures' last references go with their wrappers
            double collectMs = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            EmptyWorkingSet(GetCurrentProcess());
            return (collectMs, Environment.WorkingSet);
        }

        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet")] private static extern bool EmptyWorkingSet(IntPtr process);
    }
}
