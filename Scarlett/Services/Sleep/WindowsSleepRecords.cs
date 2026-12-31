using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Windows' own record of how the last sleeps went and how the device ended, from its System event log, as lines for
    /// Scarlett's log. Scarlett can't write anything once Windows is stuck or the battery is empty; Windows notes at the next
    /// start whether it was in the middle of going to sleep and which stop error it ended with. Only the events and fields
    /// named here are taken, none of which name a person, a file or a program. Free of Windows, so it can be tested.
    /// </summary>
    internal static class WindowsSleepRecords
    {
        private sealed record Kind(string Provider, int Id, string Says, params string[] Fields);

        private static readonly Kind[] Ends =
        {
            new("Microsoft-Windows-Kernel-Power", 41, "started without having shut down", "BugcheckCode", "BugcheckParameter1", "BugcheckParameter2",
                "BugcheckParameter3", "BugcheckParameter4", "SleepInProgress", "ConnectedStandbyInProgress", "SystemSleepTransitionsToOn",
                "Checkpoint", "CheckpointStatus", "PowerButtonTimestamp", "LongPowerButtonPressDetected", "BootAppStatus"),
            new("Microsoft-Windows-Kernel-Power", 42, "going to sleep (5 is hibernate)", "TargetState", "EffectiveState", "Reason", "Flags"),
            new("Microsoft-Windows-Kernel-Power", 107, "back from sleep", "TargetState", "EffectiveState", "WakeFromState"),
            new("Microsoft-Windows-Kernel-Boot", 16, "couldn't come back from hibernate", "Status"),
            new("Microsoft-Windows-Kernel-Boot", 27, "start (0 cold, 1 fast start, 2 from hibernate)", "BootType"),
            new("Microsoft-Windows-WER-SystemErrorReporting", 1001, "stop error", "param1"),
        };

        private static readonly Kind[] Standby =
        {
            new("Microsoft-Windows-Kernel-Power", 506, "standby begins", "Reason", "BatteryRemainingCapacityOnEnter", "BatteryFullChargeCapacityOnEnter"),
            new("Microsoft-Windows-Kernel-Power", 507, "standby ends", "Reason", "DurationInUs", "EnergyDrain", "PowerStateAc", "BatteryRemainingCapacityOnExit"),
        };

        /// <summary>The battery got down to a level a power plan names, which is when Windows itself puts the device to sleep, hibernates it or shuts it down.</summary>
        private static readonly Kind[] LowBattery =
        {
            new("Microsoft-Windows-Kernel-Power", 524, "the battery reached a level in the power plan (action 0 is nothing, 2 sleep, 3 hibernate, 4 to 6 shut down)", "Index",
                "RemainingPercentage", "IsAcOnline", "PowerPolicyAction", "PowerPolicyBatteryLevel", "IsPowerPolicyEnabled", "IsPowerActionCallIgnored"),
        };

        private static readonly Kind[] Charger =
        {
            new("Microsoft-Windows-Kernel-Power", 105, "the charger went in or out", "AcOnline", "RemainingCapacity", "FullChargeCapacity"),
        };

        /// <summary>
        /// The queries, newest events first. By number and not by time: the clock can be wrong after the battery was empty.
        /// Standby and the charger have their own, as their many events would push the rare ones out, and so has the low battery.
        /// </summary>
        public static IReadOnlyList<string> Queries { get; } = new[] { Query(Ends, 24), Query(Standby, 12), Query(LowBattery, 6), Query(Charger, 8) };

        private static string Query(Kind[] kinds, int count) =>
            "qe System /q:\"*[System[" + string.Join(" or ", kinds.GroupBy(k => k.Provider).Select(g =>
                $"(Provider[@Name='{g.Key}'] and ({string.Join(" or ", g.Select(k => $"EventID={k.Id}"))}))")) + $"]]\" /f:xml /c:{count} /rd:true";

        /// <summary>
        /// The events in the queries' XML as lines, oldest first in the order Windows wrote them. An event that can't be read
        /// is left out. Null when Windows' log couldn't be read at all.
        /// </summary>
        public static IReadOnlyList<string>? Lines(Func<string, string?> query)
        {
            var answers = Queries.Select(query).ToList();
            if (answers.All(a => a == null)) return null;
            return answers.SelectMany(a => Regex.Matches(a ?? "", @"<Event[\s>].*?</Event>", RegexOptions.Singleline).Select(m => Line(m.Value)))
                .OfType<(long Number, string Text)>().OrderBy(l => l.Number).Select(l => l.Text).ToList();
        }

        private static (long Number, string Text)? Line(string xml)
        {
            try
            {
                var root = XElement.Parse(xml);
                var ns = root.Name.Namespace;
                var system = root.Element(ns + "System")!;
                string provider = (string?)system.Element(ns + "Provider")?.Attribute("Name") ?? "";
                int id = int.Parse(system.Element(ns + "EventID")!.Value, CultureInfo.InvariantCulture);
                if (Ends.Concat(Standby).Concat(LowBattery).Concat(Charger).FirstOrDefault(k => k.Provider == provider && k.Id == id) is not { } kind) return null;
                long number = long.TryParse(system.Element(ns + "EventRecordID")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : 0;
                var time = DateTime.Parse((string)system.Element(ns + "TimeCreated")!.Attribute("SystemTime")!, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
                var data = root.Element(ns + "EventData")?.Elements(ns + "Data").ToList() ?? new List<XElement>();
                var fields = kind.Fields.Select(f => (Name: f, Value: data.FirstOrDefault(d => (string?)d.Attribute("Name") == f)?.Value.Trim()))
                    .Where(f => !string.IsNullOrEmpty(f.Value)).Select(f => $"{f.Name} {f.Value}");
                return (number, $"{time.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture)} {provider["Microsoft-Windows-".Length..]} {id}, {kind.Says}: {string.Join(", ", fields)}");
            }
            catch (Exception) { return null; }
        }
    }
}
