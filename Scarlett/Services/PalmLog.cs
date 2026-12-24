using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// What <see cref="PalmRules"/> says of the touches, put into lines for the log: at most one a minute, with the touches
    /// one by one, so a morning's play shows which rule was wrong about which. How long and how far, never where, and
    /// nothing about what was in front. No Windows calls.
    /// </summary>
    internal sealed class PalmLog
    {
        internal const double EveryMs = 60_000;
        /// <summary>So many touches are listed in a line; those that would be ignored come first.</summary>
        internal const int Listed = 40;

        private readonly List<PalmTouch> _touches = new();
        private double _since;
        private int _all, _ignored, _freed;

        /// <summary>A touch ended. A line to log, or null while the minute isn't over.</summary>
        internal string? Add(PalmTouch touch, double now)
        {
            if (_touches.Count == 0) _since = now;
            _touches.Add(touch);
            return Due(now);
        }

        /// <summary>The line, if its minute is over.</summary>
        internal string? Due(double now) => _touches.Count > 0 && now - _since >= EveryMs ? Line() : null;

        /// <summary>What wasn't logged yet, or null.</summary>
        internal string? Rest() => _touches.Count > 0 ? Line() : null;

        /// <summary>Everything since the start, for the end; null when nothing was touched.</summary>
        internal string? Total() => _all == 0 ? null : $"{_all} touches in all, {_ignored} would have been ignored, {_freed} held at first and let go for moving";

        private string Line()
        {
            int ignored = _touches.Count(t => t.Ignored), freed = _touches.Count(t => t.FreedMs != null);
            _all += _touches.Count;
            _ignored += ignored;
            _freed += freed;
            var by = new[] { PalmReason.Stick, PalmReason.Buttons, PalmReason.NotMeant, PalmReason.Edge, PalmReason.Tap }
                .Select(reason => (Name: Name(reason), Count: _touches.Count(t => t.Ignored && (t.Held & reason) != 0))).Where(r => r.Count > 0)
                .Select(r => $"{r.Name} {r.Count}");
            // In the order they came, but the ones let through are the first to go when there are too many.
            var listed = _touches.Select((touch, index) => (touch, index)).OrderBy(t => t.touch.Held == PalmReason.None).Take(Listed)
                .OrderBy(t => t.index).Select(t => Text(t.touch)).ToArray();
            string line = $"{_touches.Count} touches, {ignored} would have been ignored{(ignored > 0 ? $" ({string.Join(", ", by)})" : "")}, {freed} held at first and let go for moving: "
                + string.Join("; ", listed) + (_touches.Count > listed.Length ? $"; and {_touches.Count - listed.Length} more" : "");
            _touches.Clear();
            return line;
        }

        /// <summary>"stick 480 ms 0.4 mm", "stick 62 ms 14 mm, free after 24 ms", "ok 90 ms 21 mm".</summary>
        private static string Text(PalmTouch t) => FormattableString.Invariant($"{Names(t.Held)} {t.Ms:0} ms {(t.Mm < 10 ? t.Mm.ToString("0.0", CultureInfo.InvariantCulture) : t.Mm.ToString("0", CultureInfo.InvariantCulture))} mm")
            + (t.FreedMs is { } freed ? FormattableString.Invariant($", free after {freed:0} ms") : "")
            + (t.Others ? ", with another finger" : "") + (t.Lost ? ", became a palm" : "") + (t.Misplaced > 0 ? $", {t.Misplaced} impossible places" : "");

        private static string Names(PalmReason held) => held == PalmReason.None ? "ok"
            : string.Join("+", Enum.GetValues<PalmReason>().Where(r => r != PalmReason.None && (held & r) != 0).Select(Name));

        private static string Name(PalmReason reason) => reason switch
        {
            PalmReason.Stick => "stick", PalmReason.Buttons => "buttons", PalmReason.NotMeant => "palm", PalmReason.Edge => "edge", _ => "tap",
        };
    }
}
