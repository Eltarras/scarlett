using Scarlett.Services.Sleep;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Windows' events about sleep become lines for the log, with the known fields only and in the order they were written.</summary>
    public sealed class WindowsSleepRecordsTests
    {
        private static string Event(string provider, int id, long number, string time, string data) =>
            $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-{provider}' Guid='{{0}}'/>"
            + $"<EventID>{id}</EventID><TimeCreated SystemTime='{time}'/><EventRecordID>{number}</EventRecordID><Computer>SOMEONES-PC</Computer>"
            + $"</System><EventData>{data}</EventData></Event>";

        private static string Data(string name, string value) => $"<Data Name='{name}'>{value}</Data>";

        [Fact]
        public void AStuckHibernateReadsAsOneStory()
        {
            // The start after an empty battery has a clock behind the events before it: Windows' numbers keep the order.
            string ends = Event("Kernel-Power", 41, 12, "2026-12-29T02:21:10.1234567Z", Data("BugcheckCode", "159") + Data("SleepInProgress", "4") + Data("Secret", "x"))
                + "\r\n" + Event("Kernel-Power", 42, 11, "2026-12-29T02:17:07.5000000Z", Data("TargetState", "5") + Data("EffectiveState", "5") + Data("Reason", "7"));
            string standby = Event("Kernel-Power", 506, 10, "2026-12-29T01:57:07.7000000Z", Data("Reason", "0"));
            var lines = WindowsSleepRecords.Lines(query => query.Contains("506") ? standby : query.Contains("EventID=41 ") ? ends : "")!;
            Assert.Equal(new[]
            {
                "2026-12-29 01:57:07Z Kernel-Power 506, standby begins: Reason 0",
                "2026-12-29 02:17:07Z Kernel-Power 42, going to sleep (5 is hibernate): TargetState 5, EffectiveState 5, Reason 7",
                "2026-12-29 02:21:10Z Kernel-Power 41, started without having shut down: BugcheckCode 159, SleepInProgress 4",
            }, lines);
        }

        [Fact]
        public void ASleepAtANearlyEmptyBatterySaysSoAndWhetherTheChargerWasIn()
        {
            string low = Event("Kernel-Power", 524, 21, "2026-12-29T16:27:02Z", Data("Index", "0") + Data("ActiveBatteryCount", "1") + Data("RemainingPercentage", "5")
                + Data("IsAcOnline", "true") + Data("IsPowerActionCallIgnored", "false") + Data("PowerPolicyAction", "2") + Data("PowerPolicyBatteryLevel", "5"));
            string ends = Event("Kernel-Power", 42, 22, "2026-12-29T16:27:03Z", Data("TargetState", "5"));
            string charger = Event("Kernel-Power", 105, 20, "2026-12-29T16:20:00Z", Data("AcOnline", "true") + Data("RemainingCapacity", "3900") + Data("FullChargeCapacity", "80000"));
            Assert.Equal(new[]
            {
                "2026-12-29 16:20:00Z Kernel-Power 105, the charger went in or out: AcOnline true, RemainingCapacity 3900, FullChargeCapacity 80000",
                "2026-12-29 16:27:02Z Kernel-Power 524, the battery reached a level in the power plan (action 0 is nothing, 2 sleep, 3 hibernate, 4 to 6 shut down): "
                    + "Index 0, RemainingPercentage 5, IsAcOnline true, PowerPolicyAction 2, PowerPolicyBatteryLevel 5, IsPowerActionCallIgnored false",
                "2026-12-29 16:27:03Z Kernel-Power 42, going to sleep (5 is hibernate): TargetState 5",
            }, WindowsSleepRecords.Lines(q => q.Contains("EventID=524") ? low : q.Contains("EventID=105") ? charger : q.Contains("EventID=41 ") ? ends : "")!);
        }

        [Fact]
        public void OfAStopErrorOnlyItsNumbersAreTaken()
        {
            string stop = Event("WER-SystemErrorReporting", 1001, 5, "2026-12-29T02:28:00Z",
                Data("param1", "0x0000009f (0x0000000000000004, 0x0000000000000258)") + Data("param2", @"C:\Users\someone\MEMORY.DMP"));
            Assert.Equal("2026-12-29 02:28:00Z WER-SystemErrorReporting 1001, stop error: param1 0x0000009f (0x0000000000000004, 0x0000000000000258)",
                Assert.Single(WindowsSleepRecords.Lines(q => q.Contains("1001") ? stop : "")!));
        }

        [Fact]
        public void WhatCannotBeReadIsLeftOut()
        {
            Assert.Null(WindowsSleepRecords.Lines(_ => null));
            Assert.Empty(WindowsSleepRecords.Lines(_ => "")!);
            string good = Event("Kernel-Boot", 27, 3, "2026-12-29T02:21:09Z", Data("BootType", "0"));
            string bad = "<Event><System><Broken></Event>", other = Event("Kernel-General", 1, 4, "2026-12-29T02:21:09Z", "");
            Assert.Equal("2026-12-29 02:21:09Z Kernel-Boot 27, start (0 cold, 1 fast start, 2 from hibernate): BootType 0",
                Assert.Single(WindowsSleepRecords.Lines(q => q.Contains("506") ? null : q.Contains("EventID=41 ") ? bad + good + other : "")!));
        }

        [Fact]
        public void TheQueriesAskForTheNewestByNumberAndNotByTime()
        {
            Assert.Equal(4, WindowsSleepRecords.Queries.Count);
            Assert.All(WindowsSleepRecords.Queries, q => Assert.True(q.StartsWith("qe System /q:\"*[System[") && q.EndsWith("/rd:true") && !q.Contains("TimeCreated")));
            Assert.Contains("(Provider[@Name='Microsoft-Windows-Kernel-Boot'] and (EventID=16 or EventID=27))", WindowsSleepRecords.Queries.First());
        }
    }
}
