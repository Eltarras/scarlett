namespace Scarlett.Services
{
    /// <summary>Fires once per deliberate hold, after a released state has been observed.</summary>
    internal sealed class ControllerMenuShortcut
    {
        private bool _armed;
        private long? _downAt;

        internal void Reset()
        {
            _armed = false;
            _downAt = null;
        }

        internal bool Poll(bool down, long now)
        {
            if (!down)
            {
                _armed = true;
                _downAt = null;
                return false;
            }
            if (!_armed) return false;
            _downAt ??= now;
            if (now - _downAt.Value < 500) return false;
            _armed = false;
            return true;
        }
    }
}
