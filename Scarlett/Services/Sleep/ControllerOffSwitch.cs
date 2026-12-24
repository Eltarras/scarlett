using System;
using System.IO;

namespace Scarlett.Services.Sleep
{
    /// <summary>The two switches of the built-in controller <see cref="ControllerOffSwitch"/> works with, and what follows a switch-on.</summary>
    internal interface IControllerSwitches
    {
        /// <summary>Gamepad only is set up (GamepadRestart): the gamepad is switched in Windows, not the chip.</summary>
        bool GamepadInstalled { get; }
        bool GamepadOff();
        bool GamepadOn();
        /// <summary>The whole controller through its chip (AllyController.SetEnabled). True when it did.</summary>
        bool SetChip(bool on);
        /// <summary>The gamepad is missing from Windows although the chip is there.</summary>
        bool LeftOff();
        bool GamepadPresent();
        bool WaitForGamepad();
        bool Reconnect();
        bool RecoveryBlocked { get; }
        /// <summary>Write the mapping to the chip again.</summary>
        void Rewrite();
    }

    /// <summary>
    /// <see cref="ControlsPower"/>'s work, with the switches and the flag file passed in so it can be tested: which switch
    /// is used, the flag that says so written before it, and the way back, in this run or the one after a crash.
    /// </summary>
    internal sealed class ControllerOffSwitch
    {
        private const string GamepadFlag = "gamepad";

        private readonly Func<string> _file;
        private readonly IControllerSwitches _switches;
        private readonly object _gate = new();
        // A failed restore still needs its crash flag, but is no longer an intentional switch-off.
        private volatile bool _recoveryPending;
        public bool RecoveryPending => _recoveryPending;

        public ControllerOffSwitch(Func<string> file, IControllerSwitches switches)
        {
            _file = file;
            _switches = switches;
        }

        public bool IsOff
        {
            get
            {
                try { return File.Exists(_file()); }
                catch { return false; }
            }
        }

        public bool TurnOff()
        {
            lock (_gate)
            {
                _recoveryPending = false;
                return SwitchOff();
            }
        }

        private bool SwitchOff()
        {
            if (_switches.GamepadInstalled)
            {
                try { File.WriteAllText(_file(), GamepadFlag); }
                catch (Exception ex) { DebugLogger.Log($"[Sleep] controller left on (flag not written): {ex.Message}"); return false; }
                if (_switches.GamepadOff()) { DebugLogger.Log("[Sleep] gamepad off"); return true; }
                DebugLogger.Log("[Sleep] the gamepad didn't switch off; switching it on again");
                _switches.GamepadOn();
                try { File.Delete(_file()); } catch { }
                return false;
            }
            try { File.WriteAllText(_file(), DateTime.UtcNow.ToString("O")); } // first: a crash mid-switch still turns it back on
            catch (Exception ex) { DebugLogger.Log($"[Sleep] controller left on (flag not written): {ex.Message}"); return false; }
            if (_switches.SetChip(false)) { DebugLogger.Log("[Sleep] controller off"); return true; }
            else
            {
                DebugLogger.Log("[Sleep] controller not switched off (not found, or the chip refused)");
                try { File.Delete(_file()); } catch { }
                // A refused switch is answered by switching on again, and the chip forgets its mapping when it is.
                _switches.Rewrite();
                return false;
            }
        }

        public void TurnOn(Action<Action>? post)
        {
            lock (_gate) Restore(post);
        }

        public void Recover()
        {
            lock (_gate)
            {
                if (_switches.RecoveryBlocked || (IsOff && !RecoveryPending)) return;
                Restore(null);
            }
        }

        // Quick Resume writes the mapping itself on success. A late return still needs it.
        public bool ReconnectWhole()
        {
            lock (_gate)
            {
                if (_switches.RecoveryBlocked || IsOff) return false;
                _recoveryPending = !ReconnectAndWait();
                return !RecoveryPending;
            }
        }

        private bool ReconnectAndWait() => _switches.Reconnect() && _switches.WaitForGamepad();

        private void Restore(Action<Action>? post)
        {
            string? flag = null;
            try { if (File.Exists(_file())) flag = File.ReadAllText(_file()).Trim(); } catch { flag = ""; }
            if (RecoveryPending && _switches.GamepadPresent())
            {
                Restored(post);
                return;
            }
            if (flag == GamepadFlag)
            {
                // Only the gamepad was off: the chip still has its mapping and lights, so nothing is written again.
                if (_switches.GamepadOn())
                {
                    if (RecoveryPending) { Restored(post); return; }
                    try { File.Delete(_file()); } catch { }
                    DebugLogger.Log("[Sleep] gamepad on");
                    return;
                }
                DebugLogger.Log("[Sleep] the gamepad didn't come back on in Windows");
            }
            else if (flag == null && !RecoveryPending)
            {
                if (!_switches.LeftOff() || _switches.RecoveryBlocked) return;
                DebugLogger.Log("[Sleep] the built-in controller is switched off and nothing of Scarlett's says why; switching it on");
                // Left off in Windows (the tasks set up, Scarlett ended while it was off): that switch first.
                if (_switches.GamepadOn() && _switches.GamepadPresent()) { DebugLogger.Log("[Sleep] gamepad on"); return; }
            }
            if (flag != GamepadFlag && _switches.SetChip(true) && _switches.WaitForGamepad())
            {
                Restored(post);
                return;
            }
            // Keep the existing gamepad-only fallback on older Allys too. Without that flag,
            // only cycle a chip positively identified as missing its gamepad.
            bool missing = flag == GamepadFlag ? !_switches.GamepadPresent() : _switches.LeftOff();
            if (missing && !_switches.RecoveryBlocked)
            {
                DebugLogger.Log("[Sleep] no built-in gamepad in Windows; reconnecting the whole controller");
                if (ReconnectAndWait())
                {
                    Restored(post);
                    return;
                }
            }
            _recoveryPending = true;
            DebugLogger.Log("[Sleep] controller restore unconfirmed; the built-in gamepad is still missing");
        }

        private void Restored(Action<Action>? post)
        {
            try { File.Delete(_file()); }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] could not clear the controller flag: {ex.Message}"); }
            _recoveryPending = false;
            DebugLogger.Log("[Sleep] controller on (built-in gamepad present)");
            if (post == null) _switches.Rewrite();
            else post(_switches.Rewrite);
        }
    }
}
