using System;
using System.Collections.Generic;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Work on the built-in controller that waits while the screen is off. In standby Windows wakes the device for moments, and
    /// once more to hibernate it, with the screen off all along. Before it can hibernate, Windows waits until no device is
    /// being added, removed or switched, and stops with an error when that takes ten minutes. So a controller that seems to be
    /// missing in such a moment isn't switched off and on then; it is looked at again once the screen is on, when someone can
    /// use it. One entry for each kind of work, whatever number of notices ask for it. Free of Windows, so it can be tested.
    /// </summary>
    internal sealed class ScreenOnWait
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, Action> _waiting = new();
        private readonly Func<bool> _screenOff;

        public ScreenOnWait(Func<bool> screenOff) => _screenOff = screenOff;

        public bool Any
        {
            get { lock (_gate) return _waiting.Count > 0; }
        }

        /// <summary>
        /// True while the screen is off: the caller does nothing now, and <paramref name="then"/> runs once it is on.
        /// <paramref name="first"/>: nothing of this kind was waiting yet. False when the screen is on: the caller goes ahead.
        /// </summary>
        public bool Hold(string what, Action then, out bool first)
        {
            // Asked under the lock: a screen that comes on now empties the list after this, or is already seen here.
            lock (_gate)
            {
                first = false;
                if (!_screenOff()) return false;
                first = !_waiting.ContainsKey(what);
                _waiting[what] = then;
                return true;
            }
        }

        /// <summary>The screen is on: what waited, to be run now. Each is given once.</summary>
        public IReadOnlyList<Action> TakeAll()
        {
            lock (_gate)
            {
                if (_waiting.Count == 0) return Array.Empty<Action>();
                var all = new List<Action>(_waiting.Values);
                _waiting.Clear();
                return all;
            }
        }
    }
}
