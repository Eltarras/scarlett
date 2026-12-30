using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>How a start compares with the last ones of the same game on this device.</summary>
    internal enum StartPace
    {
        /// <summary>Nothing to say: too few starts are known, or this one isn't like the others.</summary>
        Unknown,
        /// <summary>Within twice the usual time.</summary>
        Usual,
        Longer,
    }

    /// <summary>What the loading screen says about time and progress: only what is known. No WinUI here.</summary>
    internal static class LoadingTime
    {
        /// <summary>Most starts are over before this; a clock would only make them look slow.</summary>
        internal static readonly TimeSpan From = TimeSpan.FromSeconds(10);

        /// <summary>So many starts are kept for each game, and so many it takes to call their middle one usual.</summary>
        internal const int Starts = 3;

        /// <summary>The bar shows. In the quieter look only for progress that something reported; it never stands for a guess.</summary>
        public static bool Bar(bool quiet, double? done) => !quiet || done != null;

        /// <summary>The time since Play, "0:14"; nothing for the first ten seconds.</summary>
        public static string Line(TimeSpan elapsed) => elapsed < From ? "" : OngoingStart.Time(elapsed);

        /// <summary>The middle one of the last three starts, in seconds. Null while there are fewer.</summary>
        public static int? Usual(IReadOnlyCollection<int>? last) =>
            last is { Count: >= Starts } ? last.TakeLast(Starts).OrderBy(seconds => seconds).ElementAt(Starts / 2) : null;

        /// <param name="held">An update, a question or a sleep was part of this start: it can't be compared.</param>
        public static StartPace Pace(TimeSpan elapsed, int? usual, bool held) =>
            usual is not int seconds || held ? StartPace.Unknown : elapsed.TotalSeconds > seconds * 2 ? StartPace.Longer : StartPace.Usual;

        /// <summary>"About": to five seconds, and to ten from a minute on.</summary>
        public static int About(int seconds)
        {
            int step = seconds < 60 ? 5 : 10;
            return Math.Max(5, (int)Math.Round(seconds / (double)step, MidpointRounding.AwayFromZero) * step);
        }

        /// <summary>The game's last starts with this one, the newest last.</summary>
        public static List<int> With(IReadOnlyCollection<int>? last, TimeSpan start) =>
            (last ?? Array.Empty<int>()).Append(Math.Max(1, (int)Math.Round(start.TotalSeconds))).TakeLast(Starts).ToList();
    }
}
