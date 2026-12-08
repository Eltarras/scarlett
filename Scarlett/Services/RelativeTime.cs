using System;

namespace Scarlett.Services
{
    /// <summary>How long ago something happened, in words: "Just now", "3 hours ago", "Last week".</summary>
    internal static class RelativeTime
    {
        public static string Ago(long unix)
        {
            var span = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(unix);
            if (span.TotalMinutes < 2) return L10n.Get("JustNow");
            if (span.TotalHours < 1) return L10n.Format("0MinutesAgo", (int)span.TotalMinutes);
            if (span.TotalHours < 24) return (int)span.TotalHours == 1 ? L10n.Get("AnHourAgo") : L10n.Format("0HoursAgo", (int)span.TotalHours);
            if (span.TotalDays < 2) return L10n.Get("Yesterday");
            if (span.TotalDays < 7) return L10n.Format("0DaysAgo", (int)span.TotalDays);
            if (span.TotalDays < 14) return L10n.Get("LastWeek");
            if (span.TotalDays < 60) return L10n.Format("0WeeksAgo", (int)(span.TotalDays / 7));
            return L10n.Format("0MonthsAgo", (int)(span.TotalDays / 30));
        }

        /// <summary><see cref="Ago(long)"/> for mid-sentence use: "3 h ago", "on 3 Mar".</summary>
        public static string AgoLower(DateTimeOffset when)
        {
            var a = Ago(when.ToUnixTimeSeconds());
            return char.ToLowerInvariant(a[0]) + a[1..];
        }
    }
}
