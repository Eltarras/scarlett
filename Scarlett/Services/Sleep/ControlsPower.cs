using System;
using System.IO;
using System.Threading;
using Scarlett.Services.Devices;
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
    /// The chip taking a switch-on doesn't mean Windows has the gamepad (Xbox Ally X, back from hibernation): that is
    /// checked, a missing one gets the whole controller off and on again, and after that <see cref="AllyControllerReturn"/>
    /// looks after it (<see cref="RecoveryPending"/>).
    /// </summary>
    internal static class ControlsPower
    {
        private const string FileName = "sleep-controller-off";

        private static readonly ControllerOffSwitch Controller = new(() => StateFile, new Switches());

        /// <summary>Scarlett switched the controller off and hasn't switched it on again (the flag file is there).</summary>
        public static bool IsOff => Controller.IsOff;

        /// <summary>Switch the controller off. True when it went off (it stays off until <see cref="TurnOn"/>).</summary>
        public static bool TurnOff() => Controller.TurnOff();

        /// <summary>
        /// Undo <see cref="TurnOff"/>, from this run or one that crashed, and bring back a controller that was left
        /// off some other way. Does nothing if the controller wasn't switched off. <paramref name="post"/> puts the mapping's
        /// rewrite on the UI thread (<see cref="DispatcherPost.To"/>); null writes it here.
        /// </summary>
        public static void TurnOn(Action<Action>? post)
        {
            Controller.TurnOn(post);
            // The chip may be on the bus already: then no notice of Windows' follows.
            if (RecoveryPending) AllyControllerReturn.Notice();
        }

        /// <summary>The controller was to come back and didn't (<see cref="ControllerOffSwitch.RecoveryPending"/>).</summary>
        internal static bool RecoveryPending => Controller.RecoveryPending;

        /// <summary>
        /// Not to be brought back unasked: held off for another controller, or off as a sleep starts or while a game frozen
        /// for one waits. The sleep ends with a switch-on of its own, once the game runs.
        /// </summary>
        internal static bool RecoveryBlocked => ControllerPowerHold.Active || (IsOff && SleepCoordinator.HasController);

        /// <summary>Bring back a controller whose gamepad is missing (<see cref="ControllerOffSwitch.Recover"/>). Blocks.</summary>
        internal static void Recover() => Controller.Recover();

        /// <summary>Off and on again for a resumed game (<see cref="ControllerOffSwitch.ReconnectWhole"/>). Blocks.</summary>
        internal static bool ReconnectWhole()
        {
            bool back = Controller.ReconnectWhole();
            if (RecoveryPending) AllyControllerReturn.Notice();
            return back;
        }

        /// <summary>The Ally's own switches.</summary>
        private sealed class Switches : IControllerSwitches
        {
            public bool GamepadInstalled => GamepadRestart.Installed;
            public bool GamepadOff() => GamepadRestart.SwitchOff();
            public bool GamepadOn() => GamepadRestart.SwitchOn();
            public bool SetChip(bool on) => AllyController.SetEnabled(on);
            public bool LeftOff() => AllyController.LeftOff();
            public bool ChipThere() => AllyController.ChipThere();
            public bool GamepadPresent() => AllyController.GamepadPresent();
            public bool WaitForGamepad(Func<bool> giveUp) => GamepadRestart.WaitFor(present: true, TimeSpan.FromSeconds(3), giveUp);
            public bool Reconnect() => AllyController.Reconnect();
            public bool RecoveryBlocked => ControlsPower.RecoveryBlocked;
            public IGamepadArrival WatchArrival() => new Arrival();
            public void Rewrite() => GameControllerMapping.Rewrite();
        }

        private sealed class Arrival : IGamepadArrival
        {
            private readonly ManualResetEventSlim _arrived = new();

            public Arrival() => Gamepad.GamepadAdded += Added;

            private void Added(object? sender, Gamepad gamepad) => _arrived.Set();

            public void Wait() => _arrived.Wait(TimeSpan.FromSeconds(1));

            public void Dispose()
            {
                Gamepad.GamepadAdded -= Added;
                _arrived.Dispose();
            }
        }

        private static string StateFile => Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, FileName);
    }
}
