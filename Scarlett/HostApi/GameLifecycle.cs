using System.Collections.Generic;

namespace Scarlett.HostApi
{
    /// <summary>Where a game is, as the game events have told it so far.</summary>
    public enum GameState { Running, Suspended, Exited }

    /// <summary>
    /// Keeps the game events from repeating themselves. Several sources see the same change: a game closed from Quick
    /// Resume ends there and is also seen gone by the launch's own watch, and a game Quick Resume couldn't close is frozen
    /// into it again. An event is published only when it moves its game to a different state; a game never seen before
    /// takes any event. No XAML: linked into the tests.
    /// </summary>
    /// <remarks>
    /// Sources run on different threads (see docs/host-events.md). The check is atomic; the publish after it isn't held
    /// under the same lock (handlers must be free to publish), so two sources racing on one game may deliver their
    /// events out of order. They only race when a game ends while it is being frozen or unfrozen.
    /// </remarks>
    public sealed class GameLifecycle
    {
        private readonly object _gate = new();
        // By library key. Exited games stay, so a second source's exit for the same game is still recognised.
        private readonly Dictionary<string, GameState> _states = new();

        /// <summary>Move the game to <paramref name="state"/>. False when it was there already: don't publish.</summary>
        public bool Move(string key, GameState state)
        {
            lock (_gate)
            {
                if (_states.TryGetValue(key, out var was) && was == state) return false;
                _states[key] = state;
                return true;
            }
        }
    }
}
