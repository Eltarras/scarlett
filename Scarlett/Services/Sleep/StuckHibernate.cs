using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// The device ran on for minutes after Windows should have hibernated it (<see cref="HibernateOverdue"/>), noted on the
    /// drive while it did. <paramref name="Boot"/>: Windows' number for that run of Windows. <paramref name="Percent"/>: the
    /// battery then.
    /// </summary>
    internal sealed record OverdueNote(long? Boot, double? Percent);

    /// <summary>
    /// Whether a device that was overdue to hibernate got stuck doing it. The note alone says little: Windows may have
    /// restarted, or someone switched the device off. So Windows' own record of how that run of Windows ended decides, and
    /// where it says nothing, nothing is claimed. An empty battery after an ordinary sleep has no note, as Scarlett doesn't
    /// run in standby. Free of Windows, so it can be tested.
    /// </summary>
    internal static class StuckHibernate
    {
        /// <summary>Overdue for this long is noted. A hibernate that works takes seconds, and Windows gives up after ten minutes.</summary>
        public static readonly TimeSpan NotedAfter = TimeSpan.FromMinutes(5);

        /// <summary>With less than this left when it was noted, the battery may simply have run out.</summary>
        public const double LowPercent = 10;

        /// <summary>DRIVER_POWER_STATE_FAILURE: a sleep or hibernate Windows gave up on.</summary>
        private const long PowerStateFailure = 0x9F;

        /// <summary>
        /// The newest starts of Windows (Kernel-General 12), how the run before each ended (Kernel-Boot 20) and what Windows
        /// knows of an end without shutting down (Kernel-Power 41). By number and not by time: the clock can be wrong after
        /// the battery was empty.
        /// </summary>
        public const string Query = "qe System /q:\"*[System[(Provider[@Name='Microsoft-Windows-Kernel-General'] and (EventID=12)) or "
            + "(Provider[@Name='Microsoft-Windows-Kernel-Boot'] and (EventID=20)) or "
            + "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41))]]\" /f:xml /c:60 /rd:true";

        /// <summary>
        /// Whether to call it stuck, and why or why not, for the log. <paramref name="bootNow"/>: this run of Windows.
        /// <paramref name="query"/> asks Windows' event log and returns null when it can't be read.
        /// </summary>
        public static (bool Stuck, string Why) Judge(OverdueNote note, long? bootNow, Func<string, string?> query)
        {
            if (note.Boot is not long boot || bootNow is null) return (false, "whether Windows started again can't be told");
            if (boot == bootNow) return (false, "Windows has been running since, only Scarlett ended");
            if (query(Query) is not { } xml) return (false, "Windows' record can't be read");

            var events = Read(xml);
            int end = events.FindLastIndex(e => e.Id == 20 && Number(e, "LastBootId") == boot);
            if (end < 0) return (false, "Windows has no record of how that run ended");
            if (!IsNo(events[end], "LastShutdownGood")) return (false, "Windows shut down or restarted properly");

            // Everything this start of Windows wrote: from its own "started" to the next one's.
            int from = Math.Max(events.FindLastIndex(end, e => e.Id == 12), 0);
            int next = events.FindIndex(end, e => e.Id == 12);
            var crash = events.Skip(from).Take((next < 0 ? events.Count : next) - from).LastOrDefault(e => e.Id == 41);
            if (crash == null) return (false, "Windows has no record of an end without shutting down");

            long stop = Number(crash, "BugcheckCode") ?? 0;
            if (stop == PowerStateFailure) return (true, "Windows gave up on the sleep or hibernate (stop error 0x9F)");
            if (IsYes(crash, "SleepInProgress")) return (true, "Windows was in the middle of going to sleep or hibernating");
            if (stop != 0) return (false, $"Windows ended with another stop error (0x{stop:X})");
            if (IsYes(crash, "LongPowerButtonPressDetected") || IsYes(crash, "PowerButtonTimestamp")) return (false, "the power button was held");
            if (note.Percent is not double percent) return (false, "the battery wasn't known");
            if (percent < LowPercent) return (false, "the battery was nearly empty");
            return (true, "Windows ended without a stop error and without the power button");
        }

        private sealed record Entry(int Id, long Record, IReadOnlyDictionary<string, string> Data);

        /// <summary>The events in the XML, oldest first in the order Windows wrote them. One that can't be read is left out.</summary>
        private static List<Entry> Read(string xml)
        {
            var events = new List<Entry>();
            foreach (Match m in Regex.Matches(xml, @"<Event[\s>].*?</Event>", RegexOptions.Singleline))
            {
                try
                {
                    var root = XElement.Parse(m.Value);
                    var ns = root.Name.Namespace;
                    var system = root.Element(ns + "System")!;
                    var data = new Dictionary<string, string>();
                    foreach (var d in root.Element(ns + "EventData")?.Elements(ns + "Data") ?? Enumerable.Empty<XElement>())
                        if ((string?)d.Attribute("Name") is { } name) data[name] = d.Value.Trim();
                    events.Add(new Entry(int.Parse(system.Element(ns + "EventID")!.Value, CultureInfo.InvariantCulture),
                        long.Parse(system.Element(ns + "EventRecordID")!.Value, CultureInfo.InvariantCulture), data));
                }
                catch (Exception) { }
            }
            return events.OrderBy(e => e.Record).ToList();
        }

        private static long? Number(Entry entry, string field)
        {
            if (!entry.Data.TryGetValue(field, out var text)) return null;
            bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            return long.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : null;
        }

        // Windows writes yes and no as "true" and "false" or as numbers, by event and version.
        private static bool IsYes(Entry entry, string field) =>
            entry.Data.TryGetValue(field, out var text) && (text.Equals("true", StringComparison.OrdinalIgnoreCase) || Number(entry, field) is > 0);

        private static bool IsNo(Entry entry, string field) =>
            entry.Data.TryGetValue(field, out var text) && (text.Equals("false", StringComparison.OrdinalIgnoreCase) || Number(entry, field) == 0);
    }
}
