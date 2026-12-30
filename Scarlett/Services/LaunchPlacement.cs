using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>What <see cref="LaunchPlacement"/> does to windows: Windows' own calls in the app, a record of them in the tests.</summary>
    internal interface ILaunchWindows
    {
        /// <summary>Scarlett's main window.</summary>
        IntPtr Main { get; }
        /// <summary>The loading screen's own window; zero while the page is in the main window.</summary>
        IntPtr Surface { get; }
        /// <summary>The loading screen's own window can be seen: Xbox mode can hide it.</summary>
        bool SurfaceOnScreen { get; }
        /// <summary>It is as large as the display is now: a game, or its preset, can change the resolution while it starts.</summary>
        bool SurfaceFits { get; }
        IntPtr Foreground { get; }
        DateTime Now { get; }

        /// <summary>The page goes into a window of its own (not yet shown). False when there can't be one.</summary>
        bool OpenSurface();
        /// <summary>The page goes back into the main window, and its own window away.</summary>
        void CloseSurface();
        /// <summary>The loading screen's own window over everything, the size of the display as it is now.</summary>
        void ShowSurface();
        void HideSurface();
        /// <summary>The loading screen's own window just behind another one.</summary>
        void PutSurfaceBehind(IntPtr window);

        /// <summary>The main window stays on top of everything, or no longer.</summary>
        void KeepMainOnTop(bool on);
        /// <summary>Other programs may not take the front by themselves, or may again.</summary>
        void LockForeground(bool locked);
        void SetTopmost(IntPtr window, bool topmost);
        /// <summary>A window restored if it needs it, and in front.</summary>
        void BringToFront(IntPtr window);
        /// <summary>The main window in front, also where Windows refuses at first.</summary>
        void TakeFront();
        /// <summary>A launcher's window on top and in front. True once its program is in front.</summary>
        bool PutUp(IntPtr window);
        /// <summary>A window put up is a normal one again.</summary>
        void LetDown(IntPtr window);
        /// <summary>Launchers' windows off the top.</summary>
        void PushBack(IEnumerable<IntPtr> windows);
        /// <summary>The loading screen back over what covers it.</summary>
        void RaiseOverCover(IntPtr window);

        bool IsAlive(IntPtr window);
        /// <summary>Hidden by Windows, as Xbox mode hides what isn't in front.</summary>
        bool IsCloaked(IntPtr window);
        bool SameProgram(IntPtr a, IntPtr b);
        /// <summary>Quick access, opened over the loading screen, stays above it as that is raised.</summary>
        void KeepQuickMenuOnTop();
        /// <summary>The place changed, or a window was put up: what depends on it looks again (desktop controls).</summary>
        void PlaceChanged();
    }

    /// <summary>
    /// Where the loading screen is while a game starts, and the only one to move a window or take the focus then. Where it
    /// belongs follows from three facts (Windows' prompt is in front, a launcher's window is shown, the game steps out when it
    /// is covered), in that order of weight; <see cref="LaunchTable"/> says what goes for each place.
    /// </summary>
    internal sealed class LaunchPlacement
    {
        /// <summary>How long a shown window is helped to the front: Windows may refuse at first.</summary>
        internal static readonly TimeSpan Helped = TimeSpan.FromSeconds(3);
        /// <summary>Scarlett in front this soon after showing a window isn't the player coming back.</summary>
        internal static readonly TimeSpan Settles = TimeSpan.FromSeconds(1);

        private readonly ILaunchWindows _windows;
        private readonly Action<string> _log;

        // The facts.
        private bool _open, _prompt;
        /// <summary>Windows hid the loading screen's own window during this start, so the page stays in the main window.</summary>
        private bool _inMain;
        private bool _holdFront;
        private IntPtr _launcher, _coveredGame;
        /// <summary>The player left the loading screen, and the start goes on (<see cref="LaunchPlace.Away"/>).</summary>
        private bool _away;
        /// <summary>Away, and Scarlett's own window is what the player has in front: Home.</summary>
        private bool _onHome;
        private readonly HashSet<IntPtr> _sentBack = new();

        private DateTime _launcherAt;
        /// <summary>The shown window's program has had the foreground since it was shown.</summary>
        private bool _launcherInFront;
        /// <summary>The shown launcher's other windows put up with it (a question it asked meanwhile), let down again with it.</summary>
        private readonly HashSet<IntPtr> _raised = new();
        private readonly HashSet<IntPtr> _beenBack = new();
        private readonly HashSet<IntPtr> _coveredBy = new();
        private int _launcherOverGame;

        public LaunchPlacement(ILaunchWindows windows, Action<string>? log = null)
        {
            _windows = windows;
            _log = log ?? (_ => { });
        }

        public LaunchPlace Place { get; private set; }

        /// <summary>The launcher's window that has the screen; zero for none.</summary>
        public IntPtr Launcher => _launcher;

        /// <summary>A launcher's window that has the screen, or one it opened since.</summary>
        public bool IsPutUp(IntPtr window) => window != IntPtr.Zero && _launcher != IntPtr.Zero && (window == _launcher || _raised.Contains(window));

        /// <summary>The player has been back from this window: it isn't shown by itself again, as they may want to cancel instead.</summary>
        public bool BeenBackFrom(IntPtr window) => _beenBack.Contains(window);

        /// <summary>A start begins: the loading screen goes over everything.</summary>
        /// <param name="holdFront">Launchers may not take the front by themselves. An app must be free to.</param>
        public void Open(bool holdFront = true)
        {
            if (_open) return;
            _holdFront = holdFront;
            (_open, _prompt, _inMain, _launcher, _coveredGame, _launcherOverGame) = (true, false, false, IntPtr.Zero, IntPtr.Zero, 0);
            (_away, _onHome) = (false, false);
            _sentBack.Clear();
            _beenBack.Clear();
            _coveredBy.Clear();
            Settle();
        }

        /// <summary>The start is over, whichever way: nothing of Scarlett's is on top any more, and nothing is held.</summary>
        public void Close()
        {
            if (!_open) return;
            _open = _away = false;
            LetLauncherDown();
            Settle();
        }

        /// <summary>The game's window is up and gets the screen, unless the player is in another program by now.</summary>
        /// <param name="ours">What is in front now belongs to the start: the game took the front itself, or its launcher has it.</param>
        /// <returns>False when it stays where it is.</returns>
        public bool HandOver(IntPtr game, bool ours = false)
        {
            // Nothing in front is between two windows: where the player was is where they are.
            bool front = LaunchTable.GameTakesTheScreen(Place, OnHome || ours || (_onHome && _windows.Foreground == IntPtr.Zero));
            LetLauncherDown(); // before the game comes to the front: a window let down lands above the others
            _windows.LockForeground(false);
            if (front) _windows.BringToFront(game);
            Close();
            return front;
        }

        private bool OnHome => _windows.Foreground == _windows.Main || _windows.SameProgram(_windows.Foreground, _windows.Main);

        /// <summary>The player goes to Home, or went to another program: the loading screen goes, and the start goes on.</summary>
        /// <param name="home">To Home: Scarlett takes the front, which another program can have under the loading screen.</param>
        public void Leave(bool home)
        {
            if (!_open || _away) return;
            LetLauncherDown();
            _coveredGame = IntPtr.Zero;
            _away = true;
            _onHome = home;
            Settle(takeFront: home);
        }

        /// <summary>The player wants to see the loading screen again.</summary>
        public void ComeBack()
        {
            if (!_open || !_away) return;
            _away = false;
            Settle(takeFront: true);
        }

        /// <summary>The player went to a launcher's window themselves while away: it isn't sent back behind Home.</summary>
        public void WentToLauncher() => _onHome = false;

        /// <summary>Windows asks for administrator permission: its prompt must be free to come to the front.</summary>
        public void PromptOpened()
        {
            if (_open) _windows.LockForeground(false);
        }

        /// <summary>Windows' administrator prompt is in front, or no longer.</summary>
        public void Prompt(bool inFront)
        {
            if (!_open || inFront == _prompt) return;
            _prompt = inFront;
            Settle();
        }

        /// <summary>The prompt is gone: the start goes on, and the loading screen with it.</summary>
        public void PromptAnswered()
        {
            if (!_open) return;
            _prompt = false;
            _coveredGame = IntPtr.Zero; // a game that minimised itself does so again
            // Xbox mode hides what isn't in front, the loading screen too while the prompt had the screen.
            if (_launcher == IntPtr.Zero && !_away && _windows.IsCloaked(_windows.Main))
            {
                _windows.TakeFront();
                Enter(LaunchPlace.Shown);
            }
            else Settle();
        }

        /// <summary>A launcher's window gets the screen. True when it did.</summary>
        public bool Show(IntPtr window)
        {
            if (!_open || _away || !_windows.IsAlive(window)) return false;
            if (_launcher != IntPtr.Zero && _launcher != window) LetLauncherDown();
            _launcher = window;
            _launcherAt = _windows.Now;
            _coveredGame = IntPtr.Zero;
            if (Place == LaunchPlace.Launcher) Enter(LaunchPlace.Launcher); // from one window to another
            else Settle();
            return true;
        }

        /// <summary>The launcher's window goes down again, and the loading screen comes back.</summary>
        /// <param name="takeFront">
        /// The player asked for it: Scarlett takes the front as well. The loading screen's own window never does, so the
        /// launcher would keep the front, and the controller, behind it.
        /// </param>
        public void Return(bool takeFront)
        {
            if (_launcher == IntPtr.Zero) return;
            LetLauncherDown();
            Settle(takeFront);
        }

        /// <summary>
        /// One look while a launcher's window has the screen, at every poll. It gets the front if Windows hadn't given it
        /// yet, and a window it opens since is put up as well. Once it has been in front, Scarlett in front is the player
        /// coming back; a window that closed brings the loading screen back too.
        /// </summary>
        /// <returns>False once the loading screen is back.</returns>
        public bool LookAtLauncher()
        {
            if (_launcher == IntPtr.Zero) return false;
            if (!_windows.IsAlive(_launcher))
            {
                Return(takeFront: _windows.IsCloaked(_windows.Main));
                return false;
            }
            var front = _windows.Foreground;
            var up = _windows.Now - _launcherAt;
            if (!_launcherInFront)
            {
                if (_windows.SameProgram(front, _launcher)) _launcherInFront = true;
                else if (up <= Helped && (_launcherInFront = _windows.PutUp(_launcher))) _log("the shown window has the foreground now");
                return true;
            }
            // A question the launcher asks while its window is shown opens in a window of its own: the shown one is on top
            // and would cover it.
            if (front != _launcher && _windows.SameProgram(front, _launcher) && _raised.Add(front))
            {
                _windows.SetTopmost(front, true);
                _windows.PlaceChanged(); // it may be where Steam asks
            }
            if (up <= Settles || (front != _windows.Main && (front == IntPtr.Zero || front != _windows.Surface))) return true;
            _log("back in Scarlett; showing the loading screen again");
            Return(takeFront: false);
            return false;
        }

        /// <summary>One look while the loading screen, or the game behind which it stands, has the screen, at every poll.</summary>
        /// <param name="others">The launchers' windows, and the game's that aren't the game.</param>
        /// <param name="launchers">The launchers' alone.</param>
        /// <param name="minimised">The game's own window, minimised by the game itself; zero for none.</param>
        public void Keep(IReadOnlyCollection<IntPtr> others, IReadOnlyCollection<IntPtr> launchers, IntPtr minimised)
        {
            var row = LaunchTable.Of(Place);
            if (_away)
            {
                KeepBehindHome(row, others, minimised);
                return;
            }
            if (row.PushBack) _windows.PushBack(others);
            if (row.BringGameBack && minimised != IntPtr.Zero)
            {
                // The game's own window minimised while the start was going (Cyberpunk 2077 minimises itself switching to
                // full screen): nothing can see it so, and the hand-over would never come. It is brought back, and the loading
                // screen steps behind it: covered, the game would minimise itself again.
                if (_coveredGame == IntPtr.Zero) _log("its window is minimized while starting; restoring it");
                _windows.BringToFront(minimised);
                _coveredGame = minimised;
                _launcherOverGame = 0;
                if (Place == LaunchPlace.BehindGame) Enter(LaunchPlace.BehindGame);
                else Settle();
                return;
            }
            if (Place == LaunchPlace.BehindGame)
            {
                // That holds as long as the game's window does. With a launcher over it instead, twice in a row, there is
                // nothing left to spare: the loading screen covers the launcher as before.
                _launcherOverGame = Contains(launchers, _windows.Foreground) ? _launcherOverGame + 1 : 0;
                if (_windows.IsAlive(_coveredGame) && _launcherOverGame < 2) return;
                _log("the game's window no longer has the screen; the loading screen is back on top");
                _coveredGame = IntPtr.Zero;
                _launcherOverGame = 0;
                Settle();
                return;
            }
            if (!row.Raise) return;
            if (_windows.Surface != IntPtr.Zero)
            {
                if (_windows.SurfaceOnScreen)
                {
                    if (!_windows.SurfaceFits) _windows.ShowSurface();
                    _windows.RaiseOverCover(_windows.Surface);
                    _windows.KeepQuickMenuOnTop();
                    return;
                }
                // Hidden by Windows with the rest of Scarlett: the main window can be brought back, this one can't.
                _inMain = true;
                _windows.CloseSurface();
                _windows.KeepMainOnTop(true);
                HoldFront();
            }
            _windows.RaiseOverCover(_windows.Main);
            _windows.KeepQuickMenuOnTop();
            var front = _windows.Foreground;
            if (_windows.IsCloaked(_windows.Main) && Contains(others, front) && _coveredBy.Add(front))
            {
                // Xbox mode hides what isn't in front even when it is on top. Once for each launcher that covered the screen.
                _log("restoring the loading screen after a launcher covered it");
                _windows.TakeFront();
                HoldFront();
            }
        }

        /// <summary>
        /// On Home, what the start opens stays behind it. A window that took the front from Home is sent back once; the
        /// front isn't locked for that, as the player may open a program from Home. In another program nothing is touched.
        /// </summary>
        private void KeepBehindHome(LaunchRow row, IReadOnlyCollection<IntPtr> others, IntPtr minimised)
        {
            var front = _windows.Foreground;
            if (OnHome) _onHome = true;
            else if (_onHome && front != IntPtr.Zero)
            {
                if (Contains(others, front) && _sentBack.Add(front))
                {
                    _log("a window of the start came over Home; Home is back in front");
                    _windows.PushBack(others);
                    _windows.TakeFront();
                    return;
                }
                _onHome = false;
            }
            if (!_onHome) return;
            if (row.PushBack) _windows.PushBack(others);
            // A game that minimised itself would never count as up: brought back, it has the screen, as it is about to.
            if (row.BringGameBack && minimised != IntPtr.Zero && _sentBack.Add(minimised)) _windows.BringToFront(minimised);
        }

        private static bool Contains(IReadOnlyCollection<IntPtr> windows, IntPtr window)
        {
            foreach (var one in windows) if (one == window) return window != IntPtr.Zero;
            return false;
        }

        private LaunchPlace Wanted => !_open ? LaunchPlace.Gone
            : _away ? LaunchPlace.Away
            : _launcher != IntPtr.Zero ? LaunchPlace.Launcher
            : _prompt ? LaunchPlace.BehindPrompt
            : _coveredGame != IntPtr.Zero ? LaunchPlace.BehindGame
            : LaunchPlace.Shown;

        /// <summary>The screen goes where the facts put it now.</summary>
        private void Settle(bool takeFront = false)
        {
            var to = Wanted;
            if (to == Place) return;
            if (takeFront && to != LaunchPlace.BehindPrompt) _windows.TakeFront();
            Enter(to);
        }

        /// <summary>Everything a place needs, from any other: what the place before left behind doesn't matter.</summary>
        private void Enter(LaunchPlace to)
        {
            var from = Place;
            Place = to;
            switch (to)
            {
                case LaunchPlace.Shown:
                    // Shown after Scarlett took the front, so the main window's short time on top can't end above it.
                    if (!_inMain && (_windows.Surface != IntPtr.Zero || _windows.OpenSurface()))
                    {
                        _windows.KeepMainOnTop(false);
                        _windows.ShowSurface();
                        if (from != LaunchPlace.Gone) HoldFront();
                    }
                    else
                    {
                        _windows.KeepMainOnTop(true);
                        HoldFront();
                    }
                    break;
                case LaunchPlace.BehindPrompt:
                    // Windows doesn't let a program put a window behind one of the system's (seen in the VM), so the page goes
                    // into the main window, a normal one below the prompt.
                    _windows.CloseSurface();
                    _windows.KeepMainOnTop(false);
                    _windows.LockForeground(false);
                    break;
                case LaunchPlace.BehindGame:
                    if (_windows.Surface != IntPtr.Zero && _windows.SurfaceOnScreen) _windows.PutSurfaceBehind(_coveredGame);
                    _windows.KeepMainOnTop(false);
                    _windows.LockForeground(false);
                    break;
                case LaunchPlace.Launcher:
                    if (_windows.Surface != IntPtr.Zero) _windows.HideSurface();
                    _windows.LockForeground(false);
                    _launcherInFront = _windows.PutUp(_launcher);
                    break;
                default: // away, or gone
                    _windows.CloseSurface();
                    _windows.LockForeground(false);
                    _windows.KeepMainOnTop(false);
                    break;
            }
            _windows.PlaceChanged();
        }

        private void HoldFront()
        {
            if (_holdFront) _windows.LockForeground(true);
        }

        private void LetLauncherDown()
        {
            if (_launcher == IntPtr.Zero) return;
            _windows.LetDown(_launcher);
            _beenBack.Add(_launcher);
            foreach (var window in _raised) _windows.LetDown(window);
            _beenBack.UnionWith(_raised);
            _raised.Clear();
            _launcher = IntPtr.Zero;
            _launcherInFront = false;
        }
    }
}
