using System;

namespace Scarlett.Services.Devices
{
    // The original Ally can ignore readiness queries after a cold boot until it receives
    // the ASUS greeting. Remember a successful probe across writes under AllyController's lock.
    internal sealed class AllyReadiness
    {
        private bool _ready;

        public bool Check(Action greet, Func<bool> probe, Action<int> delay)
        {
            if (!_ready) greet();
            for (int attempt = 1; attempt <= 6; attempt++)
            {
                if (probe()) return _ready = true;
                if (attempt == 1 && _ready) greet();
                if (attempt < 6) delay(2);
            }
            return _ready = false;
        }
    }
}
