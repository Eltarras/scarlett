using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A launcher's own window while a game starts: its program, when it was first seen, and how long it must be up before it may be offered.</summary>
    /// <param name="Progress">It only says that the launcher is at work (<see cref="LauncherQuestion.IsProgress"/>): nothing to do in it.</param>
    internal readonly record struct LauncherWindow(IntPtr Hwnd, uint Pid, DateTime Seen, TimeSpan Wait, bool Progress = false);

    /// <summary>Which of the launchers' windows the loading screen offers to show (Y).</summary>
    internal static class LauncherWindows
    {
        /// <summary>A window up for less than this may be one that comes and goes by itself.</summary>
        internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(3);

        /// <summary>
        /// The window to offer, null for none yet. A program is offered once a window of its has been up long enough; what
        /// is shown is the newest window of those programs: a question one asks in a window of its own (Steam's "Play
        /// anyway" when it can't sync) opens after the main windows, and Y must not show a main window over it.
        /// Of windows first seen together, those already open when the launch began, the topmost is taken. A progress window
        /// ("Launching...") is never offered.
        /// </summary>
        /// <param name="windows">In Windows' order, the topmost first.</param>
        public static IntPtr? ToOffer(IReadOnlyList<LauncherWindow> windows, DateTime now)
        {
            var programs = windows.Where(w => !w.Progress && now - w.Seen > w.Wait).Select(w => w.Pid).ToHashSet();
            if (programs.Count == 0) return null;
            return windows.Where(w => !w.Progress && programs.Contains(w.Pid) && now - w.Seen > Settled)
                .OrderByDescending(w => w.Seen).First().Hwnd;
        }
    }

    /// <summary>
    /// Tells a question a store client opens while a game starts (which version, "play anyway?", a cloud save conflict) from
    /// the windows it opens anyway: the loading screen says "Steam needs you" for the first within seconds, where the others
    /// are only offered on its hint line.
    /// </summary>
    internal static class LauncherQuestion
    {
        /// <summary>
        /// A question is asked in a window that leaves room around it; a client's main window and its store pages fill the
        /// screen from top to bottom. Its width says less: at a high display scale a question is nearly as wide as the screen.
        /// </summary>
        private const double WidestPart = 0.9, TallestPart = 0.7;

        /// <param name="title">The window's title.</param>
        /// <param name="owner">The client's name.</param>
        /// <param name="up">How long the window has been up.</param>
        /// <param name="sinceTheLaunch">It opened during this launch.</param>
        /// <param name="clientWasRunning">The client was there before the launch: one that starts opens windows of its own.</param>
        public static bool Is(string title, string owner, int width, int height, int screenWidth, int screenHeight, TimeSpan up,
            bool sinceTheLaunch, bool clientWasRunning)
        {
            if (!sinceTheLaunch || up <= LauncherWindows.Settled) return false;
            if (width >= screenWidth * WidestPart || height >= screenHeight * TallestPart) return false;
            title = title.Trim();
            // No title: a menu or a tooltip. The client's own name: its main window, or its updater.
            if (title.Length == 0 || title.Equals(owner, StringComparison.OrdinalIgnoreCase)) return false;
            return clientWasRunning && !IsProgress(title);
        }

        /// <summary>"Launching...": Steam's progress window, open at every start.</summary>
        internal static bool IsProgress(string title) => title.EndsWith("...", StringComparison.Ordinal) || title.EndsWith('…');
    }

    /// <summary>One of Steam's windows while Steam waits for the player.</summary>
    /// <param name="SinceTheLaunch">It opened during this launch.</param>
    internal readonly record struct SteamWindow(IntPtr Hwnd, string Title, int Width, int Height, DateTime Seen, bool SinceTheLaunch, bool Minimized);

    /// <summary>
    /// The window a question of Steam's is in, once Steam's log says there is one (<see cref="Library.SteamLaunchLog"/>): one of
    /// its own (which version; a license while Steam's main window is closed), or else inside Steam's main window.
    /// </summary>
    internal static class SteamQuestionWindow
    {
        /// <summary>Steam's store pages, which come up when it starts, are as tall as the screen.</summary>
        private const double TallestPart = 0.97;

        public static IntPtr? Of(IReadOnlyList<SteamWindow> windows, int screenHeight)
        {
            var titled = windows.Where(w => w.Title.Trim().Length > 0 && !LauncherQuestion.IsProgress(w.Title.Trim())).ToList();
            var own = titled.Where(w => w.SinceTheLaunch && !w.Minimized && !IsMain(w) && w.Height < screenHeight * TallestPart)
                .OrderByDescending(w => w.Seen).ToList();
            if (own.Count > 0) return own[0].Hwnd;
            var others = titled.OrderByDescending(IsMain).ThenBy(w => w.Minimized).ThenByDescending(w => (long)w.Width * w.Height).ToList();
            return others.Count > 0 ? others[0].Hwnd : null;
        }

        /// <summary>Steam's full-screen mode, which the controller drives by itself. Its name stays in Steam's other languages.</summary>
        public static bool IsBigPicture(string title) => title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase);

        private static bool IsMain(SteamWindow window) => window.Title.Trim().Equals("Steam", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What is in front while a game starts, as far as <see cref="LauncherSwitch"/> needs to know.</summary>
    internal enum LaunchFront
    {
        /// <summary>Nothing, for a moment: Windows is between two windows.</summary>
        Nothing,
        /// <summary>Windows' own way to go to another window: Task View, Alt+Tab, the taskbar, Task Manager.</summary>
        Switcher,
        /// <summary>A launcher's window, or the window the loading screen offers.</summary>
        Launcher,
        /// <summary>A program that has nothing to do with the start.</summary>
        Program,
        /// <summary>Anything else: Scarlett, the game, what Windows shows for a moment.</summary>
        Other,
    }

    /// <summary>
    /// Tells the player going to a launcher themselves from a launcher that took the front: the loading screen
    /// covers the launcher again after the second, not after the first. The player comes from one of Windows' switchers;
    /// a launcher takes the front straight from Scarlett or from another program. An Alt+Tab over before the next look (350
    /// ms) isn't seen, and a launcher that takes the front straight from a switcher counts as gone to.
    /// </summary>
    internal sealed class LauncherSwitch
    {
        private static readonly string[] Switchers =
        {
            "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", // Task View and Alt+Tab
            DesktopControls.XboxTaskViewClass, "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "TaskManagerWindow",
        };

        private bool _fromSwitcher;

        /// <summary>At the last look the player had just gone to a program that has nothing to do with the start, from a switcher.</summary>
        public bool WentElsewhere { get; private set; }

        public static bool IsSwitcher(string windowClass) => Switchers.Contains(windowClass, StringComparer.Ordinal);

        /// <summary>One look, at every poll. True when the player has just gone to the launcher from a switcher.</summary>
        public bool Went(LaunchFront front)
        {
            WentElsewhere = _fromSwitcher && front == LaunchFront.Program;
            if (front == LaunchFront.Nothing) return false;
            bool went = _fromSwitcher && front == LaunchFront.Launcher;
            _fromSwitcher = front == LaunchFront.Switcher;
            return went;
        }
    }
}
