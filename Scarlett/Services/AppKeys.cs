using Scarlett.Models;
using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>Which of a program's views is in front, for the keys the controller presses there. None: it presses none.</summary>
    internal enum AppKeysView { None, Desktop, BigPicture }

    /// <summary>
    /// "Controller presses its keys": in a program that takes the controller itself but gets nothing from it, the controller
    /// presses the program's own keys, by the player's choice for that program
    /// (<see cref="DesktopControlsSettings.KeysIn"/>), never by itself. Scarlett can't see whether another program receives
    /// the controller: Windows tells nobody, and asking the program would mean reaching into it. Where it does receive it, every
    /// press would act twice, so a guess isn't an option.
    /// Not desktop controls (their switch in Settings and the off list say nothing about it), but run by the same output
    /// (DesktopControlsService). Desktop controls turned on for the program by hand go first. RecompLauncher is the one
    /// program whose keys are known; another built the same way (Tauri, WebView2) has keys of its own.
    /// Free of Windows calls so it can be tested.
    /// </summary>
    internal static class AppKeys
    {
        /// <summary>The programs whose keys Scarlett knows, by file name, as the app lists keep them.</summary>
        public static readonly IReadOnlySet<string> Programs = new HashSet<string>(StringComparer.Ordinal) { Library.RecompLauncherInstalls.Program };

        /// <summary>The title of RecompLauncher's quick menu, a window over a running game: the game's controller is left as it is there.</summary>
        internal const string QuickMenuTitle = "RecompLauncher quick menu";

        private const int VkTab = 0x09, VkEnter = 0x0D, VkEscape = 0x1B, VkPageUp = 0x21, VkPageDown = 0x22, VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28,
            VkX = 0x58, VkY = 0x59, VkF10 = 0x79, VkF11 = 0x7A;

        /// <summary>A program in front whose keys are known.</summary>
        public static bool Knows(string? app) => app != null && Programs.Contains(app);

        /// <summary>
        /// Which keys the controller presses in the program in front, and why it presses none (for the log). Everything that
        /// keeps desktop controls off keeps these off too, except Armoury Crate being in control: it leaves the controller a
        /// controller, and the player chose this for this one program (as with a game's Mouse controls).
        /// </summary>
        public static (AppKeysView View, string? Off) Decide(DesktopControlsSettings settings, DesktopFacts facts)
        {
            string? app = DesktopMap.AppName(facts.ProgramPath);
            if (!Knows(app) || facts.ProcessId <= 4) return (AppKeysView.None, "another program");
            if (!facts.AppKeysOffered) return (AppKeysView.None, "Experimental is off");
            if (settings.KeysIn?.Contains(app!) != true) return (AppKeysView.None, "not chosen");
            if (facts.Sleeping) return (AppKeysView.None, "sleep");
            if (!facts.OnboardingDone) return (AppKeysView.None, "setup isn't finished");
            if (facts.ChosenGameHolder is { } holder) return (AppKeysView.None, $"{holder} has the controller");
            if (facts.ScarlettInFront) return (AppKeysView.None, "Scarlett is in front");
            if (facts.MenuOpen) return (AppKeysView.None, "menu open");
            if (facts.GameBarOnScreen) return (AppKeysView.None, "Game Bar is on screen");
            if (facts.LoadingScreen) return (AppKeysView.None, "the loading screen is up");
            if (facts.WindowTitle == QuickMenuTitle) return (AppKeysView.None, "its quick menu over a game");
            // Its window has no title bar to see, but Windows still counts one until Big Picture takes the whole screen. So its
            // desktop view isn't "full screen" in Xbox mode either, where it covers the screen as well.
            return (facts.FullScreen ? AppKeysView.BigPicture : AppKeysView.Desktop, null);
        }

        /// <summary>
        /// What the controller presses, whatever the Desktop map says. Big Picture has a key for each of its buttons: the D-pad
        /// and the left stick are the arrow keys, A Enter, B Escape, X and Y those letters, LB and RB Page Up and Page Down, Menu
        /// F10. The desktop view has no keys that move in four directions, only what every page has: the D-pad steps through what
        /// can be chosen (Tab and Shift + Tab), A chooses, B goes back, X opens the menu of what is chosen (Shift + F10), Y
        /// opens the on-screen keyboard, LB and RB scroll a page. The sticks point and scroll there as in desktop controls, with
        /// RT and LT to click, and Menu opens Big Picture (F11), as holding it does in RecompLauncher. View and the paddles stay free.
        /// </summary>
        public static DesktopControlsSettings Layout(DesktopControlsSettings settings, AppKeysView view)
        {
            bool big = view == AppKeysView.BigPicture;
            var s = big
                ? new DesktopControlsSettings { LeftStick = DesktopMap.StickArrows, RightStick = DesktopMap.StickNothing, AimAssistStrength = 0 }
                : settings.Copy();
            s.Map = new Dictionary<GamepadInputId, DesktopFunction>();
            foreach (var id in DesktopMap.Buttons) s.Map[id] = DesktopMap.Nothing;
            Key(GamepadInputId.A, VkEnter);
            Key(GamepadInputId.B, VkEscape);
            Key(GamepadInputId.LB, VkPageUp);
            Key(GamepadInputId.RB, VkPageDown);
            if (big)
            {
                Key(GamepadInputId.DPadUp, VkUp);
                Key(GamepadInputId.DPadDown, VkDown);
                Key(GamepadInputId.DPadLeft, VkLeft);
                Key(GamepadInputId.DPadRight, VkRight);
                Key(GamepadInputId.X, VkX);
                Key(GamepadInputId.Y, VkY);
                Key(GamepadInputId.Menu, VkF10);
            }
            else
            {
                int back = KeyCombo.Pack(VkTab, shift: true);
                Key(GamepadInputId.DPadUp, back);
                Key(GamepadInputId.DPadLeft, back);
                Key(GamepadInputId.DPadDown, VkTab);
                Key(GamepadInputId.DPadRight, VkTab);
                Key(GamepadInputId.X, KeyCombo.Pack(VkF10, shift: true));
                s.Map[GamepadInputId.Y] = DesktopMap.Action(HoldShortcuts.Keyboard);
                Key(GamepadInputId.Menu, VkF11);
                s.Map[GamepadInputId.RT] = DesktopMap.Mouse(DesktopMap.LeftClick);
                s.Map[GamepadInputId.LT] = DesktopMap.Mouse(DesktopMap.RightClick);
            }
            return s;

            void Key(GamepadInputId id, int key) => s.Map[id] = DesktopMap.Key(key);
        }

        /// <summary>Only moving repeats while held: a held A must not start a game twice, nor a held B leave page after page.</summary>
        public static bool Repeats(int keyCombo) => KeyCombo.Key(keyCombo) is VkTab or (>= VkPageUp and <= VkPageDown) or (>= VkLeft and <= VkDown);

        /// <summary>
        /// The choice for a program turned on or off. Turned on, desktop controls no longer count as turned on there: they
        /// would go first. The settings handed in stay as they are.
        /// </summary>
        public static DesktopControlsSettings With(DesktopControlsSettings settings, string app, bool on)
        {
            var next = settings.Copy();
            next.KeysIn.RemoveAll(a => a == app);
            if (!on) return next;
            next.KeysIn.Add(app);
            next.OnApps.RemoveAll(a => a == app);
            return next;
        }

        /// <summary>
        /// The log's line while such a program is in front: what the controller does there and which program has the keyboard
        /// focus (a page's is with WebView2, not with the program itself).
        /// </summary>
        public static string Describe(string app, AppKeysView view, string? off, bool desktopControls, bool fullScreen, string? focus) =>
            $"{app} in front ({(fullScreen ? "Big Picture" : "desktop view")}): "
            + (desktopControls ? "desktop controls" : view == AppKeysView.None ? $"Scarlett leaves the controller to it ({off})" : "the controller presses its keys")
            + $"; focus: {focus ?? "nothing"}";
    }
}
