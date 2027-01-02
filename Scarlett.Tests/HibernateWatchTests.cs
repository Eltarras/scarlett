using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A hibernate the device didn't come back from is noticed at the next start, once, and nothing else is taken for one.</summary>
    public sealed class HibernateWatchTests : IDisposable
    {
        private const string Event16 = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-Kernel-Boot'/>"
            + "<EventID>16</EventID></System><EventData><Data Name='Status'>3221225595</Data></EventData></Event>";

        private static readonly DateTime Began = new(2026, 12, 6, 18, 0, 0, DateTimeKind.Utc);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "scarlett-watch-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> _asked = new();
        private DateTime _now = Began;

        public void Dispose()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        private string FilePath => Path.Combine(_folder, HibernateWatch.FileName);
        private HibernateWatch NewRun() => new(FilePath, () => _now);
        private Func<string, string?> Log(string? events) => query => { _asked.Add(query); return events; };

        [Theory]
        [InlineData("adaptive")]
        [InlineData("timed")]
        public void AFailedResumeIsFoundAndRememberedUntilThePlayerIsTold(string mode)
        {
            NewRun().Begin();
            Assert.True(NewRun().FoundFailure(Log(Event16), mode));
            Assert.Contains("Kernel-Boot", Assert.Single(_asked));
            Assert.Contains("2026-12-06T18:00:00.000Z", _asked[0]);
            // Closed before the player saw it: still to tell, and not found a second time.
            var next = NewRun();
            Assert.False(next.FoundFailure(Log(Event16), "off"));
            Assert.True(next.FailureToTell);
            Assert.Equal(mode, next.FailedMode); // what "Turn it on again" brings back
            next.End();
            Assert.True(next.FailureToTell);
            next.Told();
            Assert.False(NewRun().FailureToTell);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void ACrashOrAPowerCutIsNotAFailedResume(string? events)
        {
            NewRun().Begin();
            Assert.False(NewRun().FoundFailure(Log(events), "standard"));
            Assert.False(NewRun().FailureToTell);
        }

        [Fact]
        public void WithoutHibernateInUseWindowsIsNotAsked()
        {
            var run = NewRun();
            run.Begin();
            run.End();
            Assert.False(NewRun().FoundFailure(Log(Event16), "off"));
            Assert.Empty(_asked);
        }

        [Fact]
        public void TheTimeItBeganIsKeptWhileItGoesOn()
        {
            var run = NewRun();
            run.Begin();
            _now = Began.AddHours(9);
            run.Begin();
            NewRun().FoundFailure(Log(""), "standard");
            Assert.Contains("2026-12-06T18:00:00.000Z", _asked[0]);
        }

        [Fact]
        public void TurnedOnAgainBeforeThePlayerWasToldTheNextFailureIsNoticedToo()
        {
            NewRun().Begin();
            var run = NewRun();
            run.FoundFailure(Log(Event16), "standard");
            _now = Began.AddHours(9);
            run.Begin(); // Hibernate went off with the failure: only the player turns it on
            Assert.False(run.FailureToTell);
            Assert.True(NewRun().FoundFailure(Log(Event16), "adaptive"));
            Assert.Contains("2026-12-07T03:00:00.000Z", _asked[1]);
        }

        [Fact]
        public void AFileThatCannotBeReadClaimsNothingAndIsReplaced()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(FilePath, "{ half");
            Assert.False(NewRun().FoundFailure(Log(Event16), "standard"));
            NewRun().Begin();
            Assert.True(NewRun().FoundFailure(Log(Event16), "standard"));
        }

        /// <summary>Windows' answers by question: the failed resume, and how the runs of Windows ended.</summary>
        private Func<string, string?> Windows(string? resume, string? ends) => query =>
        {
            _asked.Add(query);
            return query == StuckHibernate.Query ? ends : resume;
        };

        [Fact]
        public void AStuckHibernateIsFoundAndRememberedAsOne()
        {
            var run = NewRun();
            run.Begin();
            run.NoteOverdue(new OverdueNote(41, 78.5));
            run.Begin(); // the plans written again meanwhile
            var next = NewRun();
            Assert.True(next.FoundFailure(Windows("", StuckHibernateTests.Ended(41)), "adaptive", boot: 42));
            Assert.NotNull(next.StuckVerdict);
            Assert.True(NewRun().FailedStuck);
            Assert.Equal("adaptive", NewRun().FailedMode);
            next.Told();
            Assert.False(NewRun().FailedStuck);
        }

        [Fact]
        public void AFailedResumeIsNotCalledStuck()
        {
            NewRun().Begin();
            NewRun().NoteOverdue(new OverdueNote(41, 78.5));
            var next = NewRun();
            Assert.True(next.FoundFailure(Windows(Event16, StuckHibernateTests.Ended(41)), "standard", boot: 42));
            Assert.False(next.FailedStuck);
            Assert.True(next.FailureToTell);
        }

        [Fact]
        public void WithoutANoteTheEndOfTheLastRunIsNotLookedAt()
        {
            // The battery ran out in ordinary standby: Scarlett doesn't run there, so nothing was noted.
            NewRun().Begin();
            Assert.False(NewRun().FoundFailure(Windows("", StuckHibernateTests.Ended(41)), "adaptive", boot: 42));
            Assert.DoesNotContain(StuckHibernate.Query, _asked);
        }

        [Fact]
        public void ANoteTakenBackIsGone()
        {
            var run = NewRun();
            run.Begin();
            run.NoteOverdue(new OverdueNote(41, 78.5));
            Assert.True(run.ForgetOverdue());
            Assert.False(run.ForgetOverdue());
            Assert.True(run.UnderWay);
            Assert.False(NewRun().FoundFailure(Windows("", StuckHibernateTests.Ended(41)), "adaptive", boot: 42));
        }

        [Fact]
        public void OnlyTheFirstNoteOfAStretchCounts()
        {
            // Stuck for hours, down to an empty battery: what it had when it got stuck decides.
            var run = NewRun();
            run.Begin();
            run.NoteOverdue(new OverdueNote(41, 78.5));
            run.NoteOverdue(new OverdueNote(41, 1));
            Assert.True(NewRun().FoundFailure(Windows("", StuckHibernateTests.Ended(41)), "adaptive", boot: 42));
        }

        [Fact]
        public void WithoutHibernateInUseNothingIsNoted()
        {
            NewRun().NoteOverdue(new OverdueNote(41, 78.5));
            Assert.False(File.Exists(FilePath));
        }

        [Fact]
        public void ANoteThatIsNotStuckIsForgottenAtTheNextStart()
        {
            NewRun().Begin();
            NewRun().NoteOverdue(new OverdueNote(41, 78.5));
            Assert.False(NewRun().FoundFailure(Windows("", null), "adaptive", boot: 42));
            Assert.False(File.Exists(FilePath));
        }

        [Fact]
        public void OnlyEvent16Counts() => Assert.False(HibernateWatch.FailedResume("<Event><System><EventID>27</EventID></System><Data>16</Data></Event>"));

        [Theory]
        [InlineData(60, true, false, 1)]
        [InlineData(60, false, true, 1)]
        [InlineData(300, false, true, 5)]
        [InlineData(300, false, false, null)] // Adaptive on the charger doesn't hibernate
        [InlineData(600, false, true, null)]
        public void TheSleepScreenSaysItOnlyWhenItIsSoon(int seconds, bool pluggedInToo, bool onBattery, int? minutes) =>
            Assert.Equal(minutes, HibernatePlanner.SoonMinutes(new HibernatePlan(300, seconds, pluggedInToo, ""), onBattery));
    }
}
