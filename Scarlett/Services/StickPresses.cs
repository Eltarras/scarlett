using System;

namespace Scarlett.Services
{
    /// <summary>
    /// Turns a stick into direction presses: one as it is pushed firmly one way, and while it is held up or down one after
    /// another (left and right only pick the other slider, so they don't repeat). It counts again once it has been let go, or pushed the
    /// opposite way. A stick that rests off its centre (drift) stays far under the push that counts. Free of Windows, so
    /// it is tested; ControllerInput feeds it the right stick.
    /// </summary>
    internal sealed class StickPresses
    {
        /// <summary>How far a push must go to count, and how far back it must come to be let go.</summary>
        public const double PushAt = 0.7, LetGoAt = 0.45;
        public const int RepeatDelayMs = 380, RepeatRateMs = 95;

        private PadButton? _held;
        private long _next;
        private bool _waits = true;

        /// <summary>Nothing counts until the stick has been let go (it may be held from before this was read).</summary>
        public void Reset()
        {
            _held = null;
            _waits = true;
        }

        /// <summary>The stick at <paramref name="x"/>, <paramref name="y"/> (up positive) at <paramref name="now"/> ms: the press it makes, or null.</summary>
        public PadButton? Update(double x, double y, long now)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) < LetGoAt)
            {
                _held = null;
                _waits = false;
                return null;
            }
            if (_waits) return null;
            if (_held is not { } held) return Push(x, y, now);
            // One way while it is held, whatever it leans to besides; the opposite way is a new push.
            double along = held switch { PadButton.Up => y, PadButton.Down => -y, PadButton.Right => x, _ => -x };
            if (along <= -PushAt) return Push(x, y, now);
            if (held is not (PadButton.Up or PadButton.Down) || along < LetGoAt || now < _next) return null;
            _next = now + RepeatRateMs;
            return held;
        }

        private PadButton? Push(double x, double y, long now)
        {
            bool upright = Math.Abs(y) >= Math.Abs(x);
            if (Math.Abs(upright ? y : x) < PushAt) return null;
            _held = upright ? y > 0 ? PadButton.Up : PadButton.Down : x > 0 ? PadButton.Right : PadButton.Left;
            _next = now + RepeatDelayMs;
            return _held;
        }
    }
}
