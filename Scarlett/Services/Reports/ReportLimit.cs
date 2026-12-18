using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Reports
{
    /// <summary>Why a report can't be sent yet: none, a minute hasn't passed since the last one, or today's ten were sent.</summary>
    internal enum ReportWait { None, Minute, Day }

    /// <summary>
    /// The install's own limit on problem reports: one a minute and ten a day, the day being the UTC calendar day as the
    /// upload service counts it. The times of today's sends are kept in the settings (ProblemReportsSent).
    /// </summary>
    internal static class ReportLimit
    {
        internal const int PerDay = 10;
        internal static readonly TimeSpan Gap = TimeSpan.FromMinutes(1);
        /// <summary>A send time this far ahead of the clock is taken as the clock having been set back, and dropped.</summary>
        private static readonly TimeSpan Skew = TimeSpan.FromMinutes(1);

        /// <summary>Whether a report may be sent now, and if not, how long until it may.</summary>
        internal static (ReportWait Wait, TimeSpan Left) Check(IEnumerable<DateTime>? sentUtc, DateTime nowUtc)
        {
            var today = Today(sentUtc, nowUtc);
            if (today.Count >= PerDay) return (ReportWait.Day, nowUtc.Date.AddDays(1) - nowUtc);
            var last = Kept(sentUtc, nowUtc).DefaultIfEmpty(DateTime.MinValue).Max();
            var since = nowUtc - last;
            if (since < Gap) return (ReportWait.Minute, Gap - since);
            return (ReportWait.None, TimeSpan.Zero);
        }

        /// <summary>The send times to keep after a report was sent at <paramref name="nowUtc"/>: today's, and that one.</summary>
        internal static List<DateTime> Record(IEnumerable<DateTime>? sentUtc, DateTime nowUtc)
        {
            var kept = Today(sentUtc, nowUtc);
            kept.Add(nowUtc);
            return kept;
        }

        private static List<DateTime> Today(IEnumerable<DateTime>? sentUtc, DateTime nowUtc) =>
            Kept(sentUtc, nowUtc).Where(t => t.Date == nowUtc.Date).OrderBy(t => t).ToList();

        // Read as UTC whatever kind the settings file gave back; times far in the future are dropped.
        private static IEnumerable<DateTime> Kept(IEnumerable<DateTime>? sentUtc, DateTime nowUtc) =>
            (sentUtc ?? []).Select(t => t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc))
                .Where(t => t <= nowUtc + Skew);
    }
}
