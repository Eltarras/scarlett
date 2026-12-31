using System;

namespace Scarlett.Services
{
    /// <summary>
    /// The time a game's start is measured by. A start that takes too long is given up, and only waiting that may lead
    /// nowhere counts for that: not the time the PC slept, nor the time an update runs or a question waits for the player.
    /// </summary>
    internal sealed class LaunchClock
    {
        /// <summary>
        /// The looks come every 350 ms and take a second at the worst. One this late comes after a sleep (or a PC that stood
        /// still): nothing went on in between.
        /// </summary>
        internal static readonly TimeSpan Away = TimeSpan.FromSeconds(15);

        private readonly DateTime _started;
        private DateTime _last;
        private bool _held;

        public LaunchClock(DateTime started) => _started = _last = started;

        /// <summary>The time that doesn't count, so far.</summary>
        public TimeSpan Left { get; private set; }

        /// <summary>One look, at every poll. How long the PC was away since the last one; zero as a rule.</summary>
        public TimeSpan Look(DateTime now)
        {
            var since = now - _last;
            _last = now;
            if (since > Away)
            {
                Left += since;
                return since;
            }
            if (_held && since > TimeSpan.Zero) Left += since;
            return TimeSpan.Zero;
        }

        /// <summary>From this look on, something is going on that takes as long as it takes (or no longer is).</summary>
        public void Hold(bool held) => _held = held;

        /// <summary>The time that counts.</summary>
        public TimeSpan Elapsed(DateTime now) => now - _started - Left;
    }
}
