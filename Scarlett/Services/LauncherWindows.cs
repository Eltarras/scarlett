using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A launcher's own window while a game starts: its program, when it was first seen, and how long it must be up before it may be offered.</summary>
    internal readonly record struct LauncherWindow(IntPtr Hwnd, uint Pid, DateTime Seen, TimeSpan Wait);

    /// <summary>Which of the launchers' windows the loading screen offers to show (Y).</summary>
    internal static class LauncherWindows
    {
        /// <summary>A window up for less than this may be one that comes and goes by itself.</summary>
        internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(3);

        /// <summary>
        /// The window to offer, null for none yet. A program is offered once a window of its has been up long enough (the
        /// newest such window's); what is shown is that program's newest window: a question it asks in a window of its own
        /// (Steam's "Play anyway" when it can't sync) opens after its main window, and Y must not show the main window over it.
        /// </summary>
        public static IntPtr? ToOffer(IReadOnlyCollection<LauncherWindow> windows, DateTime now)
        {
            var waited = windows.Where(w => now - w.Seen > w.Wait).OrderByDescending(w => w.Seen).ToList();
            if (waited.Count == 0) return null;
            return windows.Where(w => w.Pid == waited[0].Pid && now - w.Seen > Settled)
                .OrderByDescending(w => w.Seen).First().Hwnd;
        }
    }

    /// <summary>
    /// Tells the player going to a launcher's window themselves (Task View, Alt+Tab) from a launcher that took the front:
    /// the loading screen covers the launcher again after the second, never after the first. The window was on offer
    /// already ("Steam is open and may need you") with something else in front, and is in front now.
    /// </summary>
    internal sealed class LauncherSwitch
    {
        private bool _offered, _inFront;

        /// <summary>One look, at every poll while the loading screen covers the launchers. True when the player went to the window.</summary>
        public bool Went(bool offered, bool inFront)
        {
            bool went = _offered && !_inFront && offered && inFront;
            (_offered, _inFront) = (offered, inFront);
            return went;
        }

        /// <summary>
        /// The window is shown above the loading screen now: still being in front just after the player came back from it
        /// (Windows can be slow to give Scarlett the front) is not going there again.
        /// </summary>
        public void Shown() => (_offered, _inFront) = (true, true);
    }
}
