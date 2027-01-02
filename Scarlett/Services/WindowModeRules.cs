using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>What Scarlett opens in on a normal desktop (Settings → System → Scarlett opens in).</summary>
    internal enum OpensIn
    {
        /// <summary>Full screen: the default, and what everything saved before counts as.</summary>
        FullScreen,
        Window,
        /// <summary>As it was when Scarlett closed.</summary>
        AsLeft,
    }

    /// <summary>What the window's X (or Alt+F4) does.</summary>
    internal enum WindowClose { Close, AskFirst }

    /// <summary>Where the window was, in screen pixels: the size it has when it isn't maximised.</summary>
    public sealed class WindowPlace
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Maximized { get; set; }
    }

    /// <summary>
    /// The decisions behind Scarlett's window on the desktop, free of Windows calls so they can be tested: who gets it, what
    /// Scarlett opens in, which places need full screen, and where the window goes. WindowMode holds the state and
    /// MainWindow.WindowMode.cs does the work.
    /// </summary>
    internal static class WindowModeRules
    {
        /// <summary>The window's smallest and first size, in Windows' scaled units.</summary>
        internal const int MinWidth = 900, MinHeight = 600, FirstWidth = 1180, FirstHeight = 760;

        /// <summary>The first size leaves some of the desktop to see, also where 200 % leaves little room: this much of the display at most.</summary>
        private const double FirstShare = 0.85;

        /// <summary>This much of the title bar stays on a display, so the window can always be taken hold of.</summary>
        private const int GripWidth = 120, GripHeight = 32;

        /// <summary>
        /// Whether the window can be had here and now: on the Experimental channel, on a living-room PC, after first-run
        /// setup, and never while Windows' Xbox mode is on.
        /// </summary>
        internal static bool Offered(bool experimental, bool livingRoom, bool onboarded, bool xboxModeOn) =>
            experimental && livingRoom && onboarded && !xboxModeOn;

        /// <summary>The saved name of a choice; null for the default, so nothing is written for it.</summary>
        internal static string? Saved(OpensIn choice) => choice switch { OpensIn.Window => "window", OpensIn.AsLeft => "last", _ => null };

        /// <summary>The choice a saved name stands for: full screen for nothing, or a name this Scarlett doesn't know.</summary>
        internal static OpensIn Read(string? saved) => saved switch { "window" => OpensIn.Window, "last" => OpensIn.AsLeft, _ => OpensIn.FullScreen };

        /// <summary>Whether Scarlett starts in the window. A start on one of full screen's own places goes there.</summary>
        internal static bool StartsInWindow(bool offered, OpensIn choice, bool leftInWindow, string? tab) =>
            offered && ShowsInWindow(tab) && (choice == OpensIn.Window || choice == OpensIn.AsLeft && leftInWindow);

        /// <summary>
        /// Whether Scarlett shows in the window as it comes back to the desktop from the background (DesktopMode): when it was
        /// in the window before Xbox mode, and otherwise as it would start.
        /// </summary>
        internal static bool ReturnsToWindow(bool offered, OpensIn choice, bool leftInWindow, bool wasInWindow, string? tab) =>
            offered && wasInWindow && ShowsInWindow(tab) || StartsInWindow(offered, choice, leftInWindow, tab);

        /// <summary>The places the window has: the games. The rest (Settings, the Store, Friends) opens full screen for now.</summary>
        internal static bool ShowsInWindow(string? tab) => tab is null or "home" or "library";

        /// <summary>The window's X: at once, or asking first while a game runs or is suspended.</summary>
        internal static WindowClose OnClose(bool gameOpen) => gameOpen ? WindowClose.AskFirst : WindowClose.Close;

        /// <summary>
        /// Where the window opens: where it was, if enough of its title bar is still on a display to take hold of it, no
        /// larger than that display; otherwise in the middle of <paramref name="main"/>, the display it opens on without a
        /// saved place. <paramref name="scale"/> is that display's (1.5 for 150 %).
        /// </summary>
        internal static ScreenBox Place(WindowPlace? saved, IReadOnlyList<ScreenBox> displays, ScreenBox main, double scale)
        {
            int minWidth = (int)(MinWidth * scale), minHeight = (int)(MinHeight * scale);
            if (saved is { Width: > 0, Height: > 0 })
            {
                var on = displays.OrderByDescending(d => GripOn(saved, d)).FirstOrDefault();
                if (displays.Count > 0 && GripOn(saved, on) >= GripWidth * GripHeight)
                {
                    int width = Math.Min(Math.Max(saved.Width, Math.Min(minWidth, on.Width)), on.Width);
                    int height = Math.Min(Math.Max(saved.Height, Math.Min(minHeight, on.Height)), on.Height);
                    return new ScreenBox(saved.X, Math.Max(saved.Y, on.Y), width, height);
                }
            }
            int w = First(FirstWidth, scale, minWidth, main.Width), h = First(FirstHeight, scale, minHeight, main.Height);
            return new ScreenBox(main.X + (main.Width - w) / 2, main.Y + (main.Height - h) / 2, w, h);
        }

        private static int First(int size, double scale, int smallest, int display) =>
            Math.Min(Math.Max(Math.Min((int)(size * scale), (int)(display * FirstShare)), smallest), display);

        /// <summary>How much of the window's title bar is on the display, in square pixels.</summary>
        private static long GripOn(WindowPlace at, ScreenBox display)
        {
            long across = Math.Min((long)at.X + at.Width, (long)display.X + display.Width) - Math.Max(at.X, display.X);
            long down = Math.Min((long)at.Y + GripHeight, (long)display.Y + display.Height) - Math.Max(at.Y, display.Y);
            return across <= 0 || down <= 0 ? 0 : across * down;
        }
    }
}
