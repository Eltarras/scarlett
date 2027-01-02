using Scarlett.Services.Devices;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.AdminSetup
{
    /// <summary>What Scarlett changes in Windows once, with an administrator's approval. In the order they are listed and run.</summary>
    internal enum AdminItem
    {
        /// <summary>Scarlett controls performance and the buttons: the maker's software (or G-Helper) is off.</summary>
        Control,
        /// <summary>This account may read Windows' graphics events (the frame counter) and power events (the power button).</summary>
        Access,
        /// <summary>The virtual display driver, so download mode can switch the screen off.</summary>
        ScreenOff,
        /// <summary>The tasks that switch only the gamepad around sleep.</summary>
        GamepadOnly,
        /// <summary>HidHide, so the Xbox button is Scarlett's. Last: its installer can take minutes.</summary>
        SystemButton,
    }

    /// <summary>Where one of them stands.</summary>
    internal enum AdminItemState
    {
        /// <summary>Nothing for this device, or not Scarlett's: it isn't listed.</summary>
        NotOffered,
        NotSetUp,
        SetUp,
        /// <summary>Set up, and it counts from the next restart.</summary>
        SetUpAtRestart,
        /// <summary>Removed, and Windows needs a restart to finish.</summary>
        RemovedAtRestart,
    }

    /// <summary>How setting one up or removing it went.</summary>
    internal enum AdminOutcome
    {
        Done,
        /// <summary>Windows' prompt was turned down: nothing changed.</summary>
        Declined,
        /// <summary>Windows or security software kept the script from running: nothing changed.</summary>
        Blocked,
        Failed,
    }

    /// <summary>
    /// The rules of the administrator set-up: which items a device has and where each stands. Kept apart from the services
    /// that know, and from the screens, so they can be checked without a device.
    /// </summary>
    internal static class AdminItems
    {
        public static IReadOnlyList<AdminItem> All { get; } = Enum.GetValues<AdminItem>();

        /// <summary>An item's name in the shared script's report (<see cref="ElevatedBatch"/>).</summary>
        public static string Name(AdminItem item) => item.ToString().ToLowerInvariant();

        /// <param name="scarlett">Scarlett controls the device.</param>
        /// <param name="supported">Scarlett can control this device.</param>
        /// <param name="livingRoom">A living-room PC leaves power to Windows: control can only be given back there.</param>
        public static AdminItemState Control(bool scarlett, bool supported, bool livingRoom) =>
            scarlett ? AdminItemState.SetUp : supported && !livingRoom ? AdminItemState.NotSetUp : AdminItemState.NotOffered;

        /// <summary>
        /// The frame counter's and the power button's access. <paramref name="takenBack"/>: it was removed here and not given
        /// since. <paramref name="status"/>: the frame counter's ("ok", "signin", "setup"). <paramref name="needsPowerButton"/>:
        /// the power button's part is still missing. <paramref name="traces"/>: something shows that Scarlett gave it (a set-up
        /// that worked, or what a script wrote down); without it, access that works is somebody else's doing and not
        /// Scarlett's to list.
        /// </summary>
        public static AdminItemState Access(bool takenBack, string status, bool needsPowerButton, bool traces)
        {
            if (takenBack || status == "setup") return AdminItemState.NotSetUp;
            if (needsPowerButton && !traces) return AdminItemState.NotSetUp;
            return traces ? AdminItemState.SetUp : AdminItemState.NotOffered;
        }

        public static AdminItemState ScreenOff(PanelOffSetupState state) => state switch
        {
            PanelOffSetupState.NotOffered => AdminItemState.NotOffered,
            PanelOffSetupState.NotSetUp => AdminItemState.NotSetUp,
            _ => AdminItemState.SetUp, // also an older driver: it is there, and switches the screen off
        };

        /// <param name="offered">Offered on this device (not on a Legion Go, where one set up earlier can still be there).</param>
        public static AdminItemState GamepadOnly(bool installed, bool available, bool offered) =>
            installed ? AdminItemState.SetUp : available && offered ? AdminItemState.NotSetUp : AdminItemState.NotOffered;

        /// <param name="offered">The channel offers the set-up. One made earlier is listed on every channel, so it can be removed.</param>
        /// <param name="repairFailed">The controller may be hidden from games: Scarlett's entries are there, whatever the state says.</param>
        public static AdminItemState SystemButton(SystemButtonSetupState state, bool offered, bool repairFailed) => state switch
        {
            SystemButtonSetupState.SetUp => AdminItemState.SetUp,
            SystemButtonSetupState.SetUpPendingRestart => AdminItemState.SetUpAtRestart,
            SystemButtonSetupState.RemovedPendingRestart => AdminItemState.RemovedAtRestart,
            _ when repairFailed => AdminItemState.SetUp,
            SystemButtonSetupState.NotInstalled or SystemButtonSetupState.NotSetUp => offered ? AdminItemState.NotSetUp : AdminItemState.NotOffered,
            _ => AdminItemState.NotOffered, // set up outside Scarlett, in another app's use, no controller, or not read yet
        };

        /// <summary>There is something of Scarlett's to take back.</summary>
        public static bool Removable(AdminItemState state) => state is AdminItemState.SetUp or AdminItemState.SetUpAtRestart;

        /// <summary>
        /// What a change came to, from its own word and what happened to the prompt it shared: a change that failed because
        /// nothing ran says so instead of blaming itself.
        /// </summary>
        public static AdminOutcome Outcome(AdminOutcome own, ElevatedBatchEnd shared) =>
            own != AdminOutcome.Failed && own != AdminOutcome.Declined ? own
            : shared == ElevatedBatchEnd.Declined ? AdminOutcome.Declined
            : shared == ElevatedBatchEnd.Blocked ? AdminOutcome.Blocked
            // Declined with a prompt that was approved: this change's script never came to its start.
            : own == AdminOutcome.Declined && shared == ElevatedBatchEnd.Ran ? AdminOutcome.Failed : own;

        /// <summary>
        /// A development preview's states ("control:set access:set screen:not"), for a PC without the device. An item that isn't
        /// named isn't offered.
        /// </summary>
        public static Dictionary<AdminItem, AdminItemState> Preview(string text)
        {
            var states = new Dictionary<AdminItem, AdminItemState>();
            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (word.Split(':') is [var name, var state] && All.Where(item => Name(item) == name).Cast<AdminItem?>().FirstOrDefault() is { } item)
                    states[item] = state switch
                    {
                        "set" => AdminItemState.SetUp,
                        "not" => AdminItemState.NotSetUp,
                        "restart" => AdminItemState.SetUpAtRestart,
                        "removed" => AdminItemState.RemovedAtRestart,
                        _ => AdminItemState.NotOffered,
                    };
            return states;
        }
    }
}
