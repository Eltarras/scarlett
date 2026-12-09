namespace Scarlett.Services
{
    /// <summary>Fires once per press, after a released state has been observed.</summary>
    internal sealed class ControllerMenuShortcut
    {
        private bool _armed;

        internal void Reset() => _armed = false;

        internal bool Poll(bool down)
        {
            if (!down)
            {
                _armed = true;
                return false;
            }
            if (!_armed) return false;
            _armed = false;
            return true;
        }
    }

    /// <summary>
    /// Fires when a button is let go after a short press. The Xbox button uses this: Windows keeps its long presses
    /// (Task View, turning the controller off), so only a tap is Scarlett's.
    /// </summary>
    internal sealed class ControllerTapShortcut
    {
        internal const int LongPressMs = 500;
        private bool _armed;
        private long? _downAt;

        internal void Reset()
        {
            _armed = false;
            _downAt = null;
        }

        internal bool Poll(bool down, long now)
        {
            if (down)
            {
                if (_armed) _downAt ??= now;
                return false;
            }
            bool tapped = _downAt is { } at && now - at < LongPressMs;
            _armed = true;
            _downAt = null;
            return tapped;
        }
    }

    /// <summary>What <see cref="ControllerPressOrHold"/> saw on a poll.</summary>
    internal enum ButtonGesture { None, Tap, Hold }

    /// <summary>
    /// Tells a tap of a button from a hold, for the Xbox Allys' Xbox button once it has a press or a hold of
    /// Scarlett's. A tap is reported when the button is let go before <see cref="ControllerTapShortcut.LongPressMs"/>;
    /// a hold once that time passes while it is still down, so the hold runs while the button is held (as the other
    /// device buttons' holds do) rather than on release, and the release after it is nothing. The button must be seen
    /// up first, so a press already down when watching starts counts for nothing.
    /// </summary>
    internal sealed class ControllerPressOrHold
    {
        private bool _armed, _held;
        private long? _downAt;

        internal void Reset()
        {
            _armed = false;
            _held = false;
            _downAt = null;
        }

        internal ButtonGesture Poll(bool down, long now)
        {
            if (!down)
            {
                bool tapped = _downAt != null && !_held;
                _armed = true;
                _held = false;
                _downAt = null;
                return tapped ? ButtonGesture.Tap : ButtonGesture.None;
            }
            if (!_armed) return ButtonGesture.None;
            _downAt ??= now;
            if (_held || now - _downAt.Value < ControllerTapShortcut.LongPressMs) return ButtonGesture.None;
            _held = true;
            return ButtonGesture.Hold;
        }
    }
}
