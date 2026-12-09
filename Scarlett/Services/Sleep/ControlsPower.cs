using System;
using System.IO;
using System.Threading;
using Windows.Gaming.Input;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// The built-in controls while download mode is dark, and across a sleep with a game frozen for it (SleepCoordinator:
    /// off before the game is frozen, on once it has resumed): the Ally's controller switched off through its controller chip
    /// (the switch AllyController.Reconnect uses), and back on afterwards with the mapping written again. A flag file
    /// next to the brightness one makes <see cref="TurnOn"/> work after a crash too. <see cref="TurnOn"/> also brings
    /// back a controller that anything else left off (Quick Resume's reconnect failing halfway did, on the ROG Xbox
    /// Ally X): it runs at every start. Both methods block: call them off the UI thread. The stick lights are
    /// SleepCoordinator's to switch, around these (AllyLighting.SetDark).
    /// With Gamepad only set up (<see cref="GamepadRestart"/>), only the gamepad is switched, in Windows: the chip keeps
    /// its mapping and lights, nothing is written again, and the controller connects once instead of twice. The flag
    /// file says which switch was used ("gamepad", or a time for the chip).
    /// </summary>
    internal static class ControlsPower
    {
        private const string FileName = "sleep-controller-off", GamepadFlag = "gamepad";

        /// <summary>Scarlett switched the controller off and hasn't switched it on again (the flag file is there).</summary>
        public static bool IsOff
        {
            get
            {
                try { return File.Exists(StateFile); }
                catch { return false; }
            }
        }

        /// <summary>Switch the controller off. True when it went off (it stays off until <see cref="TurnOn"/>).</summary>
        public static bool TurnOff()
        {
            if (GamepadRestart.Installed)
            {
                try { File.WriteAllText(StateFile, GamepadFlag); }
                catch (Exception ex) { DebugLogger.Log($"[Sleep] controller left on (flag not written): {ex.Message}"); return false; }
                if (GamepadRestart.SwitchOff()) { DebugLogger.Log("[Sleep] gamepad off"); return true; }
                DebugLogger.Log("[Sleep] the gamepad didn't switch off; switching it on again");
                GamepadRestart.SwitchOn();
                try { File.Delete(StateFile); } catch { }
                return false;
            }
            try { File.WriteAllText(StateFile, DateTime.UtcNow.ToString("O")); } // first: a crash mid-switch still turns it back on
            catch (Exception ex) { DebugLogger.Log($"[Sleep] controller left on (flag not written): {ex.Message}"); return false; }
            if (AllyController.SetEnabled(false)) { DebugLogger.Log("[Sleep] controller off"); return true; }
            else
            {
                DebugLogger.Log("[Sleep] controller not switched off (not found, or the chip refused)");
                try { File.Delete(StateFile); } catch { }
                // A refused switch is answered by switching on again, and the chip forgets its mapping when it is.
                GameControllerMapping.Rewrite();
                return false;
            }
        }

        /// <summary>
        /// Undo <see cref="TurnOff"/>, from this run or one that crashed, and bring back a controller that was left
        /// off some other way. Does nothing if the controller wasn't switched off. <paramref name="post"/> puts the mapping's
        /// rewrite on the UI thread (<see cref="DispatcherPost.To"/>); null writes it here.
        /// </summary>
        public static void TurnOn(Action<Action>? post)
        {
            string? flag = null;
            try { if (File.Exists(StateFile)) flag = File.ReadAllText(StateFile).Trim(); } catch { flag = ""; }
            if (flag == GamepadFlag)
            {
                // Only the gamepad was off: the chip still has its mapping and lights, so nothing is written again.
                if (GamepadRestart.SwitchOn())
                {
                    try { File.Delete(StateFile); } catch { }
                    DebugLogger.Log("[Sleep] gamepad on");
                    return;
                }
                DebugLogger.Log("[Sleep] the gamepad didn't come back on; switching the whole controller off and on");
                AllyController.SetEnabled(false);
            }
            else if (flag == null)
            {
                if (!AllyController.LeftOff()) return;
                DebugLogger.Log("[Sleep] the built-in controller is switched off and nothing of Scarlett's says why; switching it on");
                // Left off in Windows (the tasks set up, Scarlett ended while it was off): that switch first.
                if (GamepadRestart.SwitchOn() && !AllyController.LeftOff()) { DebugLogger.Log("[Sleep] gamepad on"); return; }
            }
            using var arrived = new ManualResetEventSlim();
            void Added(object? sender, Gamepad gamepad) => arrived.Set();
            Gamepad.GamepadAdded += Added;
            try
            {
                if (!AllyController.SetEnabled(true))
                {
                    DebugLogger.Log("[Sleep] the controller didn't come back on; trying again next start");
                    return;
                }
                try { File.Delete(StateFile); } catch { }
                // The chip acknowledges before Windows has added the gamepad (as after Reconnect); then write the mapping again.
                arrived.Wait(TimeSpan.FromSeconds(1));
                DebugLogger.Log("[Sleep] controller on");
            }
            finally { Gamepad.GamepadAdded -= Added; }
            if (post == null) GameControllerMapping.Rewrite();
            else post(GameControllerMapping.Rewrite);
        }

        private static string StateFile => Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, FileName);
    }
}
