using System;
using System.IO;
using System.Threading;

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
        /// <summary>The chip is on the bus, whatever its gamepad does.</summary>
        bool ChipThere();
        /// <summary>Windows has the gamepad.</summary>
        bool GamepadPresent();
        /// <summary>Wait a few seconds for that, or until <paramref name="giveUp"/>. True when it is there.</summary>
        bool WaitForGamepad(Func<bool> giveUp);
        /// <summary>The whole controller off and on again through its chip. True when the chip took both.</summary>
        bool Reconnect();
        /// <summary>Nothing may bring the controller back unasked now: another controller's hold, or a sleep that has it off.</summary>
        bool RecoveryBlocked { get; }
        /// <summary>Watch for the gamepad arriving in Windows, from now until disposed.</summary>
        IGamepadArrival WatchArrival();
        /// <summary>Write the mapping to the chip again.</summary>
        void Rewrite();
    }

    internal interface IGamepadArrival : IDisposable
    {
        /// <summary>Wait, briefly, until the gamepad has arrived.</summary>
        void Wait();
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
        // One switch at a time: a recovery must not run into a sleep's switch-off, or take its flag.
        private readonly object _gate = new();
        // Switch-offs waiting for the gate: a way back under way stops waiting for the gamepad, so the sleep isn't held up.
        private int _offAsked;
        private volatile bool _recoveryPending;

        /// <summary>
        /// The controller was to come back and its gamepad didn't. The flag file may still be there, for a crash, but
        /// nothing means the controller off any more. This run only.
        /// </summary>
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
            Interlocked.Increment(ref _offAsked);
            try
            {
                lock (_gate)
                {
                    _recoveryPending = false; // meant to be off from here
                    return SwitchOff();
                }
            }
            finally { Interlocked.Decrement(ref _offAsked); }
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

        /// <summary>Bring back a controller whose gamepad is missing, unasked (AllyControllerReturn). Nothing while it is meant to be off.</summary>
        public void Recover()
        {
            lock (_gate)
            {
                if (_switches.RecoveryBlocked || (IsOff && !_recoveryPending)) return;
                Restore(null);
            }
        }

        /// <summary>
        /// Off and on again while it is meant to be on (Quick Resume, which writes the mapping itself after a true). False
        /// when the gamepad didn't come back: it is then looked after like a switch-on that failed.
        /// </summary>
        public bool ReconnectWhole()
        {
            lock (_gate)
            {
                if (_switches.RecoveryBlocked || (IsOff && !_recoveryPending)) return false;
                bool back = ReconnectAndWait();
                if (back) Forget();
                // Without its chip there was nothing to switch.
                else if (_switches.ChipThere()) _recoveryPending = true;
                return back;
            }
        }

        private bool ReconnectAndWait() => _switches.Reconnect() && CameBack();

        /// <summary>
        /// The chip took a switch-on: is the gamepad back in Windows? The chip can say yes with no gamepad following (Xbox
        /// Ally X, back from hibernation). Where a missing gamepad can't be judged (AllyOwnGamepad: an original Ally
        /// without its gamepad before the switch-off), the chip's word is enough.
        /// </summary>
        private bool CameBack()
        {
            if (_switches.WaitForGamepad(() => Volatile.Read(ref _offAsked) > 0)) return true;
            return !_switches.LeftOff() && _switches.ChipThere();
        }

        private void Restore(Action<Action>? post)
        {
            string? flag = null;
            try { if (File.Exists(_file())) flag = File.ReadAllText(_file()).Trim(); } catch { flag = ""; }
            if (_recoveryPending && _switches.GamepadPresent())
            {
                DebugLogger.Log("[Sleep] the gamepad came back by itself");
                Restored(post);
                return;
            }
            if (flag == GamepadFlag)
            {
                if (_switches.GamepadOn())
                {
                    // Only the gamepad was off: the chip still has its mapping and lights, so nothing is written again. Not
                    // so after a recovery, which may have restarted the chip.
                    if (_recoveryPending) { Restored(post); return; }
                    Forget();
                    DebugLogger.Log("[Sleep] gamepad on");
                    return;
                }
                DebugLogger.Log("[Sleep] the gamepad didn't come back on in Windows");
            }
            else if (flag == null && !_recoveryPending)
            {
                if (!_switches.LeftOff()) return;
                DebugLogger.Log("[Sleep] the built-in controller is switched off and nothing of Scarlett's says why; switching it on");
                // Left off in Windows (the tasks set up, Scarlett ended while it was off): that switch first.
                if (_switches.GamepadOn() && !_switches.LeftOff()) { DebugLogger.Log("[Sleep] gamepad on"); return; }
            }
            using var arrival = _switches.WatchArrival();
            bool back = flag == GamepadFlag ? _switches.GamepadPresent() : _switches.SetChip(true) && CameBack();
            if (!back && Volatile.Read(ref _offAsked) == 0 && (flag == GamepadFlag || _switches.LeftOff()))
            {
                DebugLogger.Log("[Sleep] the built-in gamepad is missing from Windows; switching the whole controller off and on");
                back = ReconnectAndWait();
            }
            if (!back)
            {
                _recoveryPending = true;
                DebugLogger.Log("[Sleep] the built-in gamepad isn't back; trying again while Scarlett runs, or at the next start");
                return;
            }
            // Windows' own notice of the gamepad comes a moment after it is listed; then write the mapping again.
            arrival.Wait();
            Restored(post);
        }

        /// <summary>The gamepad is there again: nothing is owed any more, and the chip gets its mapping.</summary>
        private void Restored(Action<Action>? post)
        {
            Forget();
            DebugLogger.Log("[Sleep] controller on");
            if (post == null) _switches.Rewrite();
            else post(_switches.Rewrite);
        }

        private void Forget()
        {
            try { File.Delete(_file()); }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] could not clear the controller flag: {ex.Message}"); }
            _recoveryPending = false;
        }
    }
}
