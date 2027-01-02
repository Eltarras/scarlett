using System;

namespace Scarlett.Services
{
    /// <summary>
    /// One line in the log for each time a Secondary-function paddle was held and a button pressed: where the presses were
    /// seen, how often Scarlett looked, and what ran. A report of "nothing happens with the paddle first" in a game then
    /// says which step failed (the key hook missed the keys, Scarlett looked too rarely, or the button never came). One per
    /// listener, used on its thread. Free of Windows calls so it can be tested.
    /// </summary>
    internal sealed class SecondaryHoldLog
    {
        private double _from = double.NaN, _last, _gap;
        private int _ran, _taps, _onPad;
        private uint _pad;

        /// <summary>A look at the controller. now: seconds on one clock. True as a hold starts.</summary>
        internal bool Look(bool held, double now)
        {
            if (!held) return false;
            bool starts = double.IsNaN(_from);
            if (starts) { _from = _last = now; _gap = 0; _ran = _taps = _onPad = 0; _pad = 0; }
            _gap = Math.Max(_gap, now - _last);
            _last = now;
            return starts;
        }

        /// <summary>
        /// What was seen at this look. pad: the buttons with a secondary function the controller itself shows. taps: stand-in
        /// keys pressed and let go since the look before. ran: functions that started.
        /// </summary>
        internal void Saw(uint pad, int taps, int ran)
        {
            if (double.IsNaN(_from)) return;
            _onPad += System.Numerics.BitOperations.PopCount(pad & ~_pad);
            _pad = pad;
            _taps += taps;
            _ran += ran;
        }

        /// <summary>The hold is over: its line, or null when there was none or no button was pressed.</summary>
        internal string? End(string front, (int Taken, int Heard, int Missed) keys, double now)
        {
            if (double.IsNaN(_from)) return null;
            double length = now - _from, gap = Math.Max(_gap, now - _last);
            _from = double.NaN;
            if (keys.Taken + keys.Heard + keys.Missed + _onPad + _ran == 0) return null;
            return FormattableString.Invariant($"[Keys] paddle held {length * 1000:F0} ms, {front} in front: ")
                + $"presses taken by the hook {keys.Taken}, heard by the listener {keys.Heard}, seen on the controller {_onPad}; functions run {_ran}"
                + FormattableString.Invariant($"; longest time between two looks {gap * 1000:F0} ms")
                + (_taps > 0 ? $"; shorter than a look {_taps}" : "")
                + (keys.Missed > 0 ? $"; THE HOOK MISSED {keys.Missed} (the game got those keys too)" : "");
        }
    }
}
