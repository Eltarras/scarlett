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
}
