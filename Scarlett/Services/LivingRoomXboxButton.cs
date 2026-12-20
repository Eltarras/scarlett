namespace Scarlett.Services
{
    /// <summary>What a living-room PC's Xbox button does while Scarlett's menu shortcuts are on.</summary>
    internal enum LivingRoomXboxRole
    {
        /// <summary>Windows keeps it: Game Bar opens, as without Scarlett.</summary>
        Windows,
        /// <summary>It is the menu button (Settings → In game → Menu button): Scarlett's in-game menu, as View + Menu is otherwise.</summary>
        Menu,
        /// <summary>"Open Quick access instead of Game Bar" is on: what opened Game Bar opens Quick access.</summary>
        QuickAccess,
    }

    /// <summary>The line under "Open Quick access instead of Game Bar" on a living-room PC (Settings → In game), by what it says.</summary>
    internal enum LivingRoomQuickAccessNote
    {
        None,
        /// <summary>The Xbox button is the menu button, so it opens the in-game menu and not Quick access.</summary>
        XboxButtonIsMenuButton,
        /// <summary>
        /// The Xbox button still opens Game Bar: Quick access on it is on the Experimental update channel only, and the
        /// switch alone doesn't say so (Muted-Green-2880's report: the switch on, and Game Bar opening all the same).
        /// </summary>
        XboxButtonOnExperimental,
    }

    /// <summary>
    /// A living-room PC's controller is any pad: its Xbox button is read through XInput (ControllerInput.IsXboxButtonDown)
    /// and Windows opens Game Bar on it. It is Scarlett's when it is the menu button, or when "Open Quick access instead of
    /// Game Bar" is on: Game Bar is what Windows opens on it, so Quick access opens instead. The menu button comes first, so
    /// turning that switch on never takes the menu away from the button. Either way Windows' own shortcut on the button is
    /// off while Scarlett runs (WindowsControllerShortcuts.XboxButtonOff).
    /// </summary>
    internal static class LivingRoomXboxButton
    {
        internal static LivingRoomXboxRole Role(bool xboxButtonMenu, bool quickAccessReplacesGameBar) =>
            xboxButtonMenu ? LivingRoomXboxRole.Menu
            : quickAccessReplacesGameBar ? LivingRoomXboxRole.QuickAccess
            : LivingRoomXboxRole.Windows;

        /// <summary>The button is Scarlett's: Windows' Game Bar shortcut on it is off.</summary>
        internal static bool TakesButton(LivingRoomXboxRole role) => role != LivingRoomXboxRole.Windows;

        /// <summary>
        /// What the line under the switch says. Where the Xbox button opens Quick access with the switch
        /// (<paramref name="xboxButtonOffered"/>: the Experimental channel), only that the menu button has it instead
        /// when it does. Where it doesn't (Stable), that the button stays Game Bar's and where to change that, since the
        /// Xbox button is the one button a living-room PC has that opens Game Bar; not while it is the menu button,
        /// which never opened Game Bar. Never on a handheld, whose own buttons the switch acts on.
        /// </summary>
        internal static LivingRoomQuickAccessNote Note(bool livingRoom, bool xboxButtonOffered, bool xboxButtonMenu) =>
            !livingRoom ? LivingRoomQuickAccessNote.None
            : xboxButtonOffered ? (xboxButtonMenu ? LivingRoomQuickAccessNote.XboxButtonIsMenuButton : LivingRoomQuickAccessNote.None)
            : xboxButtonMenu ? LivingRoomQuickAccessNote.None
            : LivingRoomQuickAccessNote.XboxButtonOnExperimental;
    }
}
