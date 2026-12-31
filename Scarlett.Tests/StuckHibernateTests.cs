using Scarlett.Services.Sleep;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Only a device that was overdue and then ended without shutting down counts as stuck, and what else explains it doesn't.</summary>
    public sealed class StuckHibernateTests
    {
        private const long Boot = 41;
        private static readonly OverdueNote Note = new(Boot, 78.5);

        private static string Event(string provider, int id, long number, string data) =>
            $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-{provider}'/>"
            + $"<EventID>{id}</EventID><TimeCreated SystemTime='2026-12-29T02:21:09Z'/><EventRecordID>{number}</EventRecordID></System><EventData>{data}</EventData></Event>";

        private static string Data(string name, object value) => $"<Data Name='{name}'>{value}</Data>";

        /// <summary>What Windows writes at the start after the run numbered <paramref name="boot"/>, newest first.</summary>
        internal static string Ended(long boot, bool good = false, string stop = "0", string sleeping = "0", string held = "false", string pressed = "0") =>
            (good ? "" : Event("Kernel-Power", 41, boot * 100 + 9, Data("BugcheckCode", stop) + Data("SleepInProgress", sleeping)
                + Data("PowerButtonTimestamp", pressed) + Data("LongPowerButtonPressDetected", held)))
            + Event("Kernel-Boot", 20, boot * 100 + 2, Data("LastShutdownGood", good ? "true" : "false") + Data("LastBootGood", "true") + Data("LastBootId", boot))
            + Event("Kernel-General", 12, boot * 100 + 1, "");

        private static bool Stuck(string? events, OverdueNote? note = null, long? now = Boot + 1) =>
            StuckHibernate.Judge(note ?? Note, now, _ => events).Stuck;

        [Theory]
        [InlineData("159")]
        [InlineData("0x9f")]
        public void WindowsGaveUpOnTheHibernate(string stop) => Assert.True(Stuck(Ended(Boot, stop: stop)));

        [Fact]
        public void ItHungOrRanOutLongAfterWithoutAStopError() => Assert.True(Stuck(Ended(Boot)));

        [Fact]
        public void ARestartOfWindowsIsNotStuck() => Assert.False(Stuck(Ended(Boot, good: true)));

        [Fact]
        public void ScarlettAloneEndingIsNotStuck()
        {
            bool asked = false;
            Assert.False(StuckHibernate.Judge(Note, Boot, _ => { asked = true; return Ended(Boot, stop: "159"); }).Stuck);
            Assert.False(asked);
        }

        [Fact]
        public void APowerButtonHeldDownIsNotStuck()
        {
            Assert.False(Stuck(Ended(Boot, held: "true")));
            Assert.False(Stuck(Ended(Boot, pressed: "134113245678901234")));
        }

        [Fact]
        public void HeldDownWhileWindowsWasStillHibernatingItIs() => Assert.True(Stuck(Ended(Boot, held: "true", sleeping: "4")));

        [Fact]
        public void AnotherStopErrorIsNotStuck()
        {
            Assert.False(Stuck(Ended(Boot, stop: "278")));
            Assert.True(Stuck(Ended(Boot, stop: "278", sleeping: "true")));
        }

        [Theory]
        [InlineData(9.9, false)]
        [InlineData(10.0, true)]
        [InlineData(null, false)]
        public void ANearlyEmptyBatteryMayHaveRunOut(double? percent, bool stuck) => Assert.Equal(stuck, Stuck(Ended(Boot), new OverdueNote(Boot, percent)));

        [Fact]
        public void ANearlyEmptyBatteryDoesNotHideWhatWindowsSays() => Assert.True(Stuck(Ended(Boot, stop: "159"), new OverdueNote(Boot, 3)));

        [Fact]
        public void TheEndOfThatRunCountsAndNoOther()
        {
            // It got stuck, then ran and was shut down properly before Scarlett started again.
            Assert.True(Stuck(Ended(Boot + 1, good: true) + Ended(Boot, stop: "159"), now: Boot + 2));
            // That run ended well; the one after it crashed.
            Assert.False(Stuck(Ended(Boot + 1, stop: "159") + Ended(Boot, good: true), now: Boot + 2));
            Assert.False(Stuck(Ended(Boot - 1, stop: "159")));
        }

        [Fact]
        public void WithoutWindowsRecordNothingIsClaimed()
        {
            Assert.False(Stuck(null));
            Assert.False(Stuck(""));
            Assert.False(Stuck("<Event><System><Broken></Event>"));
            Assert.False(Stuck(Ended(Boot, stop: "159"), now: null));
            Assert.False(Stuck(Ended(Boot, stop: "159"), new OverdueNote(null, 78.5)));
            // An end that wasn't good, without the event that says how.
            Assert.False(Stuck(Event("Kernel-Boot", 20, 2, Data("LastShutdownGood", "false") + Data("LastBootId", Boot))));
        }
    }
}
