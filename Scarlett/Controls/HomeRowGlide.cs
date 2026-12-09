using System;
using System.Diagnostics;

namespace Scarlett.Controls
{
    /// <summary>
    /// Where a value the compositor is easing has got to, worked out on the UI thread from when the ease started. The
    /// compositor has the real value; this is for what the UI thread still decides: which tile a tap is on, where the
    /// ring's target is right now, and the size of the few tiles XAML lays out.
    /// </summary>
    internal struct HomeRowGlide
    {
        private double _from, _to, _speed;
        private long _at;

        internal readonly double To => _to;

        internal readonly double Now
        {
            get
            {
                if (_from == _to) return _to;
                return _to + (_from - _to) * Math.Exp(-_speed * Stopwatch.GetElapsedTime(_at).TotalSeconds);
            }
        }

        internal readonly bool Moving(double within) => Math.Abs(Now - _to) >= within;

        internal void Go(double to, double speed)
        {
            _from = Now;
            _to = to;
            _speed = speed;
            _at = Stopwatch.GetTimestamp();
        }

        internal void Jump(double to) => _from = _to = to;
    }
}
