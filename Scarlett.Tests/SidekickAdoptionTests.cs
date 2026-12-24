using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SidekickAdoptionTests
    {
        [Fact]
        public void AGamesOwnWindowFillsTheScreenWithoutAnAppFrame()
        {
            // A borderless full-screen game, with the taskbar showing or not.
            Assert.True(SidekickAdoption.LooksLikeTheGame(1920, 1080, 1920, 1080, appFrame: false, maximized: false));
            Assert.True(SidekickAdoption.LooksLikeTheGame(1920, 1032, 1920, 1080, appFrame: false, maximized: false));
            // A launcher's windowed UI is desktop-app UI however big: Cyberpunk 2077's REDlauncher at three quarters.
            Assert.False(SidekickAdoption.LooksLikeTheGame(1440, 810, 1920, 1080, appFrame: false, maximized: false));
            // A maximised window is an app's, however frameless — the launcher maximised is no better.
            Assert.False(SidekickAdoption.LooksLikeTheGame(1920, 1080, 1920, 1080, appFrame: false, maximized: true));
            // A framed window is an app's at any size.
            Assert.False(SidekickAdoption.LooksLikeTheGame(1920, 1080, 1920, 1080, appFrame: true, maximized: false));
        }

        [Fact]
        public void AWindowIsTakenOnlyAfterALongEnoughQuiet()
        {
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            Assert.False(adoption.QuietEnough(7, t));
            Assert.False(adoption.QuietEnough(7, t.AddSeconds(19)));
            Assert.True(adoption.QuietEnough(7, t.AddSeconds(20)));
            // The first up time is kept, however often the window is seen.
            adoption.WindowUp(7, t.AddMinutes(5));
            Assert.True(adoption.QuietEnough(7, t.AddSeconds(20)));
        }

        [Fact]
        public void ASidekickThatStartsTheGameIsNeverTakenForTheGame()
        {
            // REDlauncher's window comes up, then it starts the game: the launcher is a launcher, refused for good.
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            var procs = new[] { (Pid: 9u, Parent: 7u, Recorded: (uint?)null, Name: "Cyberpunk2077", Started: (DateTime?)t.AddSeconds(8)) };
            Assert.True(SidekickAdoption.StartedSomething(procs, 7, t, _ => false));
            adoption.Refuse(7);
            Assert.True(adoption.Refused(7));
            Assert.False(adoption.QuietEnough(7, t.AddMinutes(1)));
        }

        [Fact]
        public void APollsUpdateRefusesASidekickThatGoesOnToStartSomething()
        {
            // The wiring the monitor runs each poll: REDlauncher's window comes up, then it starts the game —
            // the update refuses it for good, and the launch follows what it started instead.
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            var procs = new[] { (Pid: 9u, Parent: 7u, Recorded: (uint?)null, Name: "Cyberpunk2077", Started: (DateTime?)t.AddSeconds(8)) };
            adoption.Update(procs, _ => false);
            Assert.True(adoption.Refused(7));
            Assert.False(adoption.QuietEnough(7, t.AddMinutes(1)));
        }

        [Fact]
        public void TheGamesOwnWindowSurvivesThePollsUpdates()
        {
            // A window that is the game starts nothing of its own after it comes up — not its workers started
            // before, not a crash reporter after — so the update leaves it eligible, and quiet takes it.
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            var procs = new[]
            {
                (Pid: 5u, Parent: 7u, Recorded: (uint?)null, Name: "ClientWorker", Started: (DateTime?)t.AddSeconds(-30)),
                (Pid: 6u, Parent: 7u, Recorded: (uint?)null, Name: "crashpad_handler", Started: (DateTime?)t.AddSeconds(2)),
            };
            adoption.Update(procs, n => n.Contains("crashpad", StringComparison.OrdinalIgnoreCase));
            Assert.False(adoption.Refused(7));
            Assert.True(adoption.QuietEnough(7, t.AddSeconds(20)));
        }

        [Fact]
        public void AWindowThatIsTheGameIsTakenWhenNothingComesFromIt()
        {
            // The publisher's client whose window is the game starts nothing of its own after the window: taken
            // once quiet. A child started before the window (its own workers) doesn't refuse it, and neither do
            // background helpers.
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            var procs = new[]
            {
                (Pid: 5u, Parent: 7u, Recorded: (uint?)null, Name: "ClientWorker", Started: (DateTime?)t.AddSeconds(-30)),
                (Pid: 6u, Parent: 7u, Recorded: (uint?)null, Name: "crashpad_handler", Started: (DateTime?)t.AddSeconds(2)),
            };
            Assert.False(SidekickAdoption.StartedSomething(procs, 7, t, n => n.Contains("crashpad", StringComparison.OrdinalIgnoreCase)));
            Assert.True(adoption.QuietEnough(7, t.AddSeconds(20)));
        }

        [Fact]
        public void AParentGoneByTheNextPollIsStillTheOnesWhoStartedIt()
        {
            // The launcher handed over between two polls and is gone: the lineage still names it, and the window
            // it left behind is not taken.
            var adoption = new SidekickAdoption(TimeSpan.FromSeconds(20));
            var t = new DateTime(2026, 12, 14, 12, 0, 0);
            adoption.WindowUp(7, t);
            var procs = new[] { (Pid: 9u, Parent: 0u, Recorded: (uint?)7, Name: "thing", Started: (DateTime?)t.AddSeconds(5)) };
            Assert.True(SidekickAdoption.StartedSomething(procs, 7, t, _ => false));
        }
    }
}
