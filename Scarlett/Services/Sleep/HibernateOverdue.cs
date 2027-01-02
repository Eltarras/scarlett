using System;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Notices that the device is still running although Windows should have hibernated it. When a hibernate timeout runs out
    /// in standby, Windows wakes the device, and Scarlett with it, for about ten seconds and is gone. A ROG Xbox Ally X20 ran
    /// on for ten minutes instead and then stopped for good (KingMonke90's log, 2026-12-28), and nothing in the log said that
    /// anything was wrong. Fed by Hibernation's beat, once a minute while Scarlett runs; it only says when to write a line.
    /// Free of Windows, so it can be tested.
    /// </summary>
    internal sealed class HibernateOverdue
    {
        /// <summary>Two looks further apart than this: the device slept in between, so it hasn't been running all along.</summary>
        private static readonly TimeSpan Steady = TimeSpan.FromSeconds(75);

        /// <summary>Said after this many minutes of running on, and every hour after the last.</summary>
        private static readonly int[] Marks = { 2, 5, 9, 15, 30, 60 };

        private DateTime _off, _last, _runningSince;
        private bool _slept;
        private int _said;

        /// <summary>The device has been overdue without a break up to the last look, long enough to say so.</summary>
        public bool RunsOn => _said > 0;

        /// <summary>
        /// One look while the screen is off. <paramref name="offUtc"/>: when it went off. <paramref name="timeoutSeconds"/>: the
        /// hibernate timeout that counts now, null when there is none. <paramref name="asked"/>: Scarlett asked for this sleep;
        /// otherwise a device that never slept (a video, a download with the screen off) isn't due to hibernate either.
        /// Returns when it was due and for how long the device has been running since, when that is worth a line now.
        /// </summary>
        public (DateTime DueUtc, TimeSpan Running)? Look(DateTime offUtc, DateTime nowUtc, int? timeoutSeconds, bool asked)
        {
            if (offUtc != _off)
            {
                _off = offUtc;
                _slept = false;
                // The look before was up to a beat before the screen went off.
                if (_last < offUtc - Steady || _last > nowUtc) _last = offUtc;
                Restart(offUtc);
            }
            var since = nowUtc - _last;
            _last = nowUtc;
            if (since > Steady || since < TimeSpan.Zero)
            {
                _slept = true;
                Restart(nowUtc);
            }
            if (timeoutSeconds is not > 0 || !(asked || _slept)) return null;
            var due = offUtc.AddSeconds(timeoutSeconds.Value);
            var running = nowUtc - (_runningSince > due ? _runningSince : due);
            if (running < TimeSpan.FromMinutes(MarkAfter(_said))) return null;
            while (running >= TimeSpan.FromMinutes(MarkAfter(_said))) _said++;
            return (due, running);
        }

        private void Restart(DateTime from)
        {
            _runningSince = from;
            _said = 0;
        }

        private static int MarkAfter(int said) => said < Marks.Length ? Marks[said] : Marks[^1] * (said - Marks.Length + 2);
    }
}
