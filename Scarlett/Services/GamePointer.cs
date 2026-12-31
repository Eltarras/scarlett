using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.MouseControls;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// Settings → In game → Hide the mouse pointer in games (experimental, off by default): over which game that may be done
    /// now. Asked again when the window in front, the settings, desktop controls, a game's anti-cheat check or sleep change.
    /// Off, nothing of it runs and no game is looked at. UI thread.
    /// </summary>
    internal static class GamePointer
    {
        private static DispatcherQueue? _dispatcher;
        private static bool _screenOff;
        private static (string Key, int Pid, GamePointerRules Rules)? _run;
        /// <summary>The game last in front, for the switch's note once Scarlett is in front of it.</summary>
        private static (string Key, string Name, GamePointerOff Why)? _behind;

        /// <summary>Whether the setting is there: on the Experimental channel.</summary>
        internal static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.HidePointerInGames);

        internal static void Start(DispatcherQueue dispatcher)
        {
            _dispatcher = dispatcher;
            ForegroundMonitor.Changed += Refresh;
            SettingsStore.Changed += Later;
            GameControlsService.Checked += CheckedGame;
            SleepCoordinator.ActiveChanged += Later;
            OverlayService.DisplayChanged += Display;
            Refresh();
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Stop()
        {
            if (_dispatcher == null) return;
            _dispatcher = null;
            ForegroundMonitor.Changed -= Refresh;
            SettingsStore.Changed -= Later;
            GameControlsService.Checked -= CheckedGame;
            SleepCoordinator.ActiveChanged -= Later;
            OverlayService.DisplayChanged -= Display;
            BackgroundGamepad.SetPointerWatch(false);
            GamePointerHider.Stop();
        }

        private static void Later() => _dispatcher?.TryEnqueue(Refresh);
        private static void CheckedGame(string key) { if (SettingsStore.Data.HidePointerInGames) Later(); }
        private static void Display(bool on) => _dispatcher?.TryEnqueue(() => { _screenOff = !on; Refresh(); });

        internal static void Refresh()
        {
            if (_dispatcher == null) return;
            bool chosen = Offered && SettingsStore.Data.HidePointerInGames;
            var front = chosen ? LaunchMonitor.Foreground : IntPtr.Zero;
            // The process inside a Store game's frame.
            int pid = front == IntPtr.Zero || ScarlettScreens.IsScreen(front) ? 0 : DesktopControlsService.WindowProcessId(front);
            var game = pid > 4 && DesktopControlsService.LibraryGame(pid) is { IsApp: false } found ? found : null;
            var facts = new GamePointerFacts(chosen, ExperimentalFeatures.Channel, game != null,
                game != null ? GameControlsService.KnownRunning(game, pid)?.Allowed : null,
                game != null ? ProcessElevation.Of((uint)pid) : null, DesktopControlsService.Active, SleepCoordinator.Active || _screenOff);
            var why = GamePointerRules.Why(facts);
            if (game != null)
            {
                if (why != GamePointerOff.Looking && _behind != (game.Key, game.Name, why))
                {
                    _behind = (game.Key, game.Name, why);
                    DebugLogger.Log($"[Pointer] in {game.Name}: {(why == GamePointerOff.No ? "hidden while the controller is used" : $"left alone ({why})")}");
                }
                if (_run is not { } run || run.Key != game.Key || run.Pid != pid) _run = (game.Key, pid, new GamePointerRules());
            }
            bool may = why == GamePointerOff.No;
            BackgroundGamepad.SetPointerWatch(may);
            GamePointerHider.Set(may ? new GamePointerHider.Target(front, game!.Name, _run!.Value.Rules) : null);
        }

        /// <summary>Under the switch: why it does nothing in the game that runs now; null: nothing to say.</summary>
        internal static string? Note() =>
            SettingsStore.Data.HidePointerInGames && _behind is { } behind && GamePointerRules.NoteKey(behind.Why) is { } key
            && PowerService.RunningGames().Any(game => game.Key == behind.Key) ? L10n.Format(key, behind.Name) : null;
    }
}
