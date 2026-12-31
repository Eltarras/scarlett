using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>Whose window is in front, as <see cref="AheadFront"/> sees it.</summary>
    internal enum AheadWindow
    {
        /// <summary>No window, or the empty one Xbox mode puts up when it has nothing to show.</summary>
        Nothing,
        Scarlett,
        /// <summary>The launcher Scarlett started ahead.</summary>
        Launcher,
        /// <summary>Any other program, Task View included.</summary>
        Other,
    }

    /// <summary>What to do about the launcher's window in front.</summary>
    internal enum AheadAct
    {
        None,
        /// <summary>Put it below the other windows, and Scarlett in front.</summary>
        Behind,
        /// <summary>It keeps coming back: minimise it, and Scarlett in front.</summary>
        Minimise,
    }

    /// <summary>
    /// A launcher Scarlett started ahead (<see cref="PreloadLaunchers"/>) doesn't keep the front over Home: nobody asked for
    /// it, and with it in front no button reaches Scarlett. A launcher can take the front more than once as it starts, with a
    /// splash screen, then a sign-in, then its main window: on a Legion Go 2 Ubisoft Connect took it back 1.5 s after it was
    /// put behind, and stayed for 11 minutes.
    /// <para>
    /// It is the player's from the moment they go to it: through Task View or another program, by something they opened in
    /// Scarlett, by starting a game, or by using it while it is in front. From then on nothing is taken from it any more.
    /// </para>
    /// One per launcher and start, told of every change of the window in front, and once a second while
    /// <see cref="LookAgain"/> says so. Pure: the tests check it.
    /// </summary>
    internal sealed class AheadFront
    {
        /// <summary>A launcher that comes to the front this soon after an input elsewhere was gone to.</summary>
        internal static readonly TimeSpan Asked = TimeSpan.FromSeconds(5);
        /// <summary>What the player opened in Scarlett may take this long to show.</summary>
        internal static readonly TimeSpan Opening = TimeSpan.FromSeconds(30);
        /// <summary>Input this soon after it came up was still meant for Scarlett.</summary>
        internal static readonly TimeSpan Meant = TimeSpan.FromSeconds(0.5);
        /// <summary>Between two tries while it stays in front.</summary>
        internal static readonly TimeSpan Again = TimeSpan.FromSeconds(1);
        /// <summary>The tries of this long count together.</summary>
        internal static readonly TimeSpan Together = TimeSpan.FromSeconds(60);
        /// <summary>After so many it is minimised instead, and after so many it is only tried every <see cref="Slowly"/>, so the screen doesn't flicker.</summary>
        internal const int Gently = 3, Firmly = 6;
        internal static readonly TimeSpan Slowly = TimeSpan.FromSeconds(30);

        private readonly Queue<TimeSpan> _taken = new();
        private TimeSpan _last;
        private TimeSpan? _since, _left;
        private bool _homeSeen, _between, _overHome;

        /// <summary>The player went to it: it is left alone for good.</summary>
        internal bool Theirs { get; private set; }

        /// <param name="home">Scarlett was in front as it was started.</param>
        internal AheadFront(bool home) => _homeSeen = home;

        /// <summary>One look.</summary>
        /// <param name="at">On one clock for all times here.</param>
        /// <param name="input">The player's last input, from any device; null for none.</param>
        /// <param name="opened">When Scarlett last opened something outside itself for the player; null for never.</param>
        /// <param name="game">A game starts or runs.</param>
        internal AheadAct Look(TimeSpan at, AheadWindow front, TimeSpan? input, TimeSpan? opened, bool game)
        {
            if (Theirs) return AheadAct.None;
            if (front != AheadWindow.Launcher)
            {
                _since = null;
                if (front == AheadWindow.Scarlett)
                {
                    _homeSeen = true;
                    _between = false;
                    _left = null;
                }
                else
                {
                    _left ??= at;
                    _between |= front == AheadWindow.Other;
                }
                return AheadAct.None;
            }
            // The game's launch deals with its launchers' windows itself, and a game can need them.
            if (game || at - opened < Opening) return LeaveIt();
            if (_since == null)
            {
                _since = at;
                // Away from Home by themselves, in another program: from there they may have gone to it, or it came over that one.
                bool away = _between && input > _left;
                if (away && at - input < Asked) return LeaveIt();
                _overHome = _homeSeen && !away;
            }
            if (!_overHome) return input > _since + Meant ? LeaveIt() : AheadAct.None;

            while (_taken.TryPeek(out var first) && at - first > Together) _taken.Dequeue();
            int taken = _taken.Count;
            // It could not be kept away, and they use it now.
            if (taken >= Firmly && input > _last + Meant) return LeaveIt();
            // Come back since the last try: at once. Still there: a little later.
            if (taken >= Firmly ? at - _last < Slowly : taken > 0 && _since <= _last && at - _last < Again) return AheadAct.None;
            _taken.Enqueue(at);
            _last = at;
            return taken < Gently ? AheadAct.Behind : AheadAct.Minimise;
        }

        /// <summary>
        /// Whether to look again in <see cref="Again"/>, with no news from Windows: while the launcher is in front, and after a
        /// change until it has settled. In the middle of a change Windows can say that nothing is in front, and then
        /// nothing more once the launcher is.
        /// </summary>
        /// <param name="looks">How often it was looked since the last change, this time included.</param>
        internal static bool LookAgain(AheadWindow front, int looks) =>
            front is AheadWindow.Launcher or AheadWindow.Nothing || looks <= Settling;

        /// <summary>So many more looks after a change.</summary>
        internal const int Settling = 2;

        private AheadAct LeaveIt()
        {
            Theirs = true;
            return AheadAct.None;
        }
    }
}
