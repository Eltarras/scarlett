namespace Scarlett.Services.Devices
{
    /// <summary>
    /// When to ask a sensor that may not exist on this device (the Allys answer no graphics card temperature, it seems). One
    /// that has never answered and failed <see cref="Tries"/> times in a row is asked twice a minute instead of every second;
    /// its reading is none either way. One that has answered once is always asked. No WinUI: linked into the tests.
    /// </summary>
    internal sealed class SilentSensor
    {
        internal const int Tries = 5;
        internal const long RestMs = 30_000;

        private readonly object _gate = new();
        private bool _answered;
        private int _failures;
        private long _askedAt;

        public bool MayAsk(long now)
        {
            lock (_gate) return _answered || _failures < Tries || now - _askedAt >= RestMs;
        }

        public void Asked(bool answered, long now)
        {
            lock (_gate)
            {
                _askedAt = now;
                if (answered) _answered = true;
                else if (_failures < Tries) _failures++;
            }
        }
    }
}
