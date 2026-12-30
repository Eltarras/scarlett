using System;

namespace Scarlett.Services
{
    /// <summary>Whose window is in front while Scarlett starts and isn't there itself (<see cref="StartFront.Of"/>).</summary>
    internal enum StartWindow
    {
        /// <summary>No window, or the empty one Xbox mode puts up when it has nothing to show.</summary>
        Nothing,
        /// <summary>One of Windows' own screens that pass over others: Xbox mode's own frame, Game Bar, Start, Search.</summary>
        Windows,
        /// <summary>The desktop, a launcher or the maker's software: what opens by itself at sign-in.</summary>
        SignIn,
        /// <summary>Anything else: a game, an administrator prompt, a program somebody opened.</summary>
        Other,
    }

    /// <summary>Why a look says nothing about the front.</summary>
    internal enum StartHold
    {
        None,
        /// <summary>A game starts or runs, a menu is open, the device goes to sleep: the front is somebody's by right.</summary>
        Busy,
        /// <summary>The lock screen or Windows' secure desktop is up. The time it is up doesn't count.</summary>
        Locked,
    }

    /// <summary>
    /// Whether a Scarlett that has just started takes the front. Its screens read the controller only while its window is
    /// in front, and a start by Windows (the home app at sign-in) left that to Windows: when Windows didn't hand the front
    /// over, or took it away again, no button reached Scarlett until the screen was touched. On a Legion Go 2 that took up
    /// to two minutes, with nothing or one of Windows' own screens in front.
    /// <para>
    /// It only takes what nobody asked for: no window at all, one of Windows' own screens that was there as Scarlett
    /// started or came up without any input, and right after sign-in what opens by itself then. Never from a game, an
    /// administrator prompt or any other program.
    /// </para>
    /// One per start, fed with looks a few times a second (<see cref="AfterStart"/>). Pure: the tests check it.
    /// </summary>
    internal sealed class StartFront
    {
        /// <summary>How long after its start Scarlett looks after the front.</summary>
        internal static readonly TimeSpan Watched = TimeSpan.FromSeconds(60);
        /// <summary>At most this much of the time between two looks counts: right after Windows starts Scarlett can be held up for long.</summary>
        internal static readonly TimeSpan MostPerLook = TimeSpan.FromSeconds(2);
        /// <summary>Windows usually hands the front over within a second, by way of no window at all: it goes first.</summary>
        internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(1.5);
        /// <summary>Input this shortly before a window came up is what opened it.</summary>
        internal static readonly TimeSpan Asked = TimeSpan.FromSeconds(1.5);
        /// <summary>No window after an input: a program somebody opened may take this long to show.</summary>
        internal static readonly TimeSpan Opening = TimeSpan.FromSeconds(6);
        /// <summary>A window that keeps coming back is not fought over.</summary>
        internal const int MostTimes = 3;

        private readonly bool _firstSinceSignIn;
        private TimeSpan _last, _watched;
        private TimeSpan? _since;
        private string? _name;
        private bool _inFront, _first = true, _there, _asked, _afterHold;

        /// <summary>When Scarlett was first seen in front; null: not yet.</summary>
        internal TimeSpan? FirstInFront { get; private set; }
        /// <summary>How often it was out of front after being in it, and how often the front was asked for.</summary>
        internal int Lost { get; private set; }
        internal int Taken { get; private set; }

        /// <summary>The last look: another window has been in front for a while, and Scarlett stays behind it for now.</summary>
        internal bool Stays { get; private set; }

        /// <param name="firstSinceSignIn">Scarlett's first start since the player signed in to Windows (<see cref="SignInSession"/>).</param>
        internal StartFront(bool firstSinceSignIn) => _firstSinceSignIn = firstSinceSignIn;

        /// <summary>The time is up: nothing is taken any more.</summary>
        internal bool Over => _watched > Watched;

        /// <summary>One look. True: take the front now.</summary>
        /// <param name="at">Since the watch began, right after Scarlett showed its window.</param>
        /// <param name="name">The window in front, to tell one from the next.</param>
        /// <param name="input">The player's last input on the same clock (below zero: before the start), null for none.</param>
        internal bool Look(TimeSpan at, bool inFront, StartWindow window, string? name, StartHold hold, TimeSpan? input)
        {
            if (hold != StartHold.Locked) _watched += at - _last < MostPerLook ? at - _last : MostPerLook;
            _last = at;
            Stays = false;
            if (hold != StartHold.None)
            {
                _since = null;
                _afterHold = true; // the input that unlocked the device didn't open what comes next
                return false;
            }
            if (inFront)
            {
                FirstInFront ??= at;
                _inFront = true;
                _since = null;
                _first = _afterHold = false;
                return false;
            }
            if (_inFront) Lost++;
            _inFront = false;
            if (_since == null || name != _name)
            {
                _asked = !_first && !_afterHold && input is { } i && at - i < Asked;
                _since = at;
                _name = name;
                // What was in front as Scarlett started stays "there before" only until something else comes.
                _there = _first;
                _first = _afterHold = false;
            }
            var waited = at - _since.Value;
            if (Over || waited < Settled) return false;
            if (Taken >= MostTimes || !Free(window, waited, input)) { Stays = true; return false; }
            Taken++;
            _since = at; // refused, or lost again at once: the next try waits as long
            return true;
        }

        private bool Free(StartWindow window, TimeSpan waited, TimeSpan? input) => window switch
        {
            StartWindow.Nothing => !_asked || waited >= Opening,
            // One that was there as Scarlett started is left over from before it. One that came later may be the player's,
            // also when they use it now.
            StartWindow.Windows => _there || (!_asked && !(input > _since)),
            StartWindow.SignIn => _firstSinceSignIn && !(input > TimeSpan.Zero),
            _ => false,
        };

        /// <summary>Launchers that open a window of their own at sign-in. (Steam's full-screen mode was chosen: not that one.)</summary>
        private static readonly string[] Launchers =
        {
            "steam", "steamwebhelper", "EpicGamesLauncher", "upc", "UbisoftConnect", "EADesktop", "EALauncher", "Battle.net", "GalaxyClient",
        };
        private static readonly string[] Makers = { "ArmouryCrate", "LegionSpace", "LegionGo", "GHelper" };

        /// <param name="program">Its program without ".exe", null when there is no window.</param>
        internal static StartWindow Of(string? program, string? windowClass, bool fullScreen)
        {
            if (string.IsNullOrEmpty(program)) return StartWindow.Nothing;
            if (program.Equals("explorer", StringComparison.OrdinalIgnoreCase))
            {
                if (windowClass == "GamingFallbackWindow") return StartWindow.Nothing;
                if (windowClass is "Progman" or "WorkerW") return StartWindow.SignIn;
            }
            if (MenuFrontRules.LookUnder(program, windowClass)) return StartWindow.Windows;
            foreach (var name in Launchers)
                if (program.Equals(name, StringComparison.OrdinalIgnoreCase)) return fullScreen ? StartWindow.Other : StartWindow.SignIn;
            foreach (var start in Makers)
                if (program.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return StartWindow.SignIn;
            return StartWindow.Other;
        }

        /// <summary>
        /// For the log, once per start: which of the three ways the controller can seem dead after a start this was.
        /// </summary>
        /// <param name="input">There was any input since the start: the controller's own reports, touch, a key.</param>
        /// <param name="reading">One of Scarlett's screens reads the controller.</param>
        internal static string Outcome(bool inFront, bool pressed, bool input, bool reading, int gamepads) =>
            pressed ? "the controller works in Scarlett"
            : !inFront ? "Scarlett isn't in front, so its screens don't read the controller"
            : !reading ? "Scarlett is in front, but none of its screens reads the controller"
            : gamepads == 0 ? "Scarlett is in front, but Windows lists no gamepad"
            : input ? "Scarlett is in front and reads the controller; there was input, but no press of a button came"
            : "Scarlett is in front and reads the controller; nobody pressed anything yet";
    }
}
