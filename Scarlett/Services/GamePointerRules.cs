using Scarlett.Services.MouseControls;

namespace Scarlett.Services
{
    /// <summary>What decides whether Scarlett may hide the pointer over what is in front (<see cref="GamePointerRules.Why"/>).</summary>
    /// <param name="Chosen">Settings → In game → Hide the mouse pointer in games.</param>
    /// <param name="Game">A game of the library is in front; not a stream, whose game runs somewhere else.</param>
    /// <param name="Allowed">What was found about anti-cheat, as for Mouse controls; null: still being looked at.</param>
    /// <param name="Administrator">The game runs as administrator; null: Windows doesn't say.</param>
    /// <param name="ControllerIsMouse">Desktop controls or Mouse controls are on: the controller moves the pointer.</param>
    /// <param name="Sleeping">Scarlett is putting the device to sleep, or its screen is off.</param>
    internal readonly record struct GamePointerFacts(bool Chosen, UpdateChannel Channel, bool Game, MouseControlsAllowed? Allowed,
        bool? Administrator, bool ControllerIsMouse, bool Sleeping);

    /// <summary>Why the pointer is left alone.</summary>
    internal enum GamePointerOff { No, NotChosen, NoGame, Sleeping, ControllerIsMouse, AntiCheat, Unchecked, Administrator, Looking }

    /// <summary>One look at the pointer.</summary>
    /// <param name="Showing">Windows says the program in front shows one. What GamePointerHider hides counts as shown there.</param>
    /// <param name="InputAge">Milliseconds since the last mouse, keyboard or touch input, also one a program sent. A program that puts the pointer in a place doesn't count as input.</param>
    /// <param name="GyroAge">Milliseconds since Scarlett's gyro aiming last moved the pointer.</param>
    internal readonly record struct PointerLook(bool Showing, int X, int Y, long InputAge, long GyroAge);

    /// <summary>
    /// When the mouse pointer is hidden over a game while the controller is used (GamePointerHider does it): once the game
    /// shows one, the controller is in use and the pointer has stood still for <see cref="StillMs"/>. Any movement brings it
    /// back, except Scarlett's own gyro aiming. Where the pointer moves without a mouse behind it, the game moves it with the
    /// controller and needs it: after <see cref="OwnMoves"/> times in a row that game is left alone until it closes. Once isn't
    /// enough, since many games put the pointer in the middle when a menu opens.
    /// One for each run of a game. WinUI-free; times are milliseconds on one clock (Environment.TickCount64).
    /// </summary>
    internal sealed class GamePointerRules
    {
        internal const long StillMs = 1000;
        /// <summary>While the controller is used and the pointer shows, it is looked at this often.</summary>
        internal const int LookEveryMs = 500;
        /// <summary>Pixels the pointer has to go before it counts as moved: a mouse on a desk jitters.</summary>
        internal const int MoveSteps = 3;
        /// <summary>While it is hidden, the pointer is looked at this often in case Windows' notice of a movement didn't come.</summary>
        internal const int HiddenLookMs = 100;
        /// <summary>Input this long before the hidden pointer moved is what moved it, with room for a late look.</summary>
        internal const long InputMs = 500;
        /// <summary>Movement this long after gyro's last is still gyro's.</summary>
        internal const long GyroMs = 150;
        internal const int OwnMoves = 3;
        /// <summary>Moves by the game further apart than this start over: a menu now and then, not a pointer on the stick.</summary>
        internal const long OwnMovesMs = 10_000;
        /// <summary>Movement that leaves the pointer where it is (a game that puts it back each time) brings it back after this many.</summary>
        internal const int Nudges = 3;

        private (int X, int Y)? _at;
        private long _stillSince, _lookedAt = long.MinValue, _ownMoveAt = long.MinValue;
        private int _ownMoves, _nudges;

        internal bool Hidden { get; private set; }

        /// <summary>The game moves the pointer itself: it isn't hidden there any more.</summary>
        internal bool LeftAlone => _ownMoves >= OwnMoves;

        /// <summary>Why the pointer is left alone here; No: it may be hidden.</summary>
        internal static GamePointerOff Why(GamePointerFacts facts) =>
            !facts.Chosen || !ExperimentalFeatures.IsOn(ExperimentalFeature.HidePointerInGames, facts.Channel) ? GamePointerOff.NotChosen
            : !facts.Game ? GamePointerOff.NoGame
            : facts.Sleeping ? GamePointerOff.Sleeping
            : facts.ControllerIsMouse ? GamePointerOff.ControllerIsMouse
            : facts.Allowed switch
            {
                null => GamePointerOff.Looking,
                MouseControlsAllowed.Yes => facts.Administrator == false ? GamePointerOff.No : GamePointerOff.Administrator,
                MouseControlsAllowed.AntiCheat => GamePointerOff.AntiCheat,
                _ => GamePointerOff.Unchecked,
            };

        /// <summary>The text that says so under the switch, for the reasons a player can't see; null for the others.</summary>
        internal static string? NoteKey(GamePointerOff why) => why switch
        {
            GamePointerOff.AntiCheat => "HidePointerInGamesAntiCheat0",
            GamePointerOff.Unchecked => "HidePointerInGamesUnchecked0",
            _ => null,
        };

        /// <summary>The controller is in use, and the pointer looks like this now. True: hide it.</summary>
        internal bool ControllerUsed(PointerLook look, long now)
        {
            if (Hidden || LeftAlone) return false;
            // Whatever happened since the last look may have moved it: the controller can have been idle in between.
            long since = _lookedAt == long.MinValue ? 0 : now - _lookedAt;
            _lookedAt = now;
            if (!look.Showing)
            {
                _at = null; // where it shows again, it starts over
                return false;
            }
            if (_at is not { } at)
            {
                Seen(look, now);
                return false;
            }
            if (Distance(look, at) >= MoveSteps)
            {
                bool gyro = look.GyroAge <= since;
                if (!gyro && look.InputAge > since) OwnMove(now);
                if (gyro) _at = (look.X, look.Y); else Seen(look, now);
                if (!gyro) return false;
            }
            if (now - _stillSince < StillMs) return false;
            Hidden = true;
            _nudges = 0;
            _at = (look.X, look.Y);
            return true;
        }

        /// <summary>A look at the hidden pointer; <paramref name="noticed"/>: Windows said it moved, wherever it is now. True: show it.</summary>
        internal bool Moved(PointerLook look, long now, bool noticed)
        {
            if (!Hidden || _at is not { } at) return false;
            if (look.GyroAge < GyroMs)
            {
                _at = (look.X, look.Y);
                return false;
            }
            bool input = look.InputAge <= InputMs;
            if (Distance(look, at) < MoveSteps && !(noticed && input && ++_nudges >= Nudges)) return false;
            if (!input) OwnMove(now);
            Hidden = false;
            _lookedAt = now;
            Seen(look, now);
            return true;
        }

        /// <summary>The pointer is shown again for another reason (the game isn't in front any more). True when it was hidden.</summary>
        internal bool Show()
        {
            _at = null;
            _lookedAt = long.MinValue;
            bool was = Hidden;
            Hidden = false;
            return was;
        }

        private void OwnMove(long now)
        {
            if (LeftAlone) return;
            if (_ownMoveAt != long.MinValue && now - _ownMoveAt > OwnMovesMs) _ownMoves = 0;
            _ownMoveAt = now;
            _ownMoves++;
        }

        private void Seen(PointerLook look, long now)
        {
            _at = (look.X, look.Y);
            _stillSince = now;
        }

        private static int Distance(PointerLook look, (int X, int Y) at) => System.Math.Abs(look.X - at.X) + System.Math.Abs(look.Y - at.Y);
    }
}
