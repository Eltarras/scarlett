using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LauncherWindowsTests
    {
        private static readonly DateTime Start = new(2026, 12, 22, 18, 0, 0, DateTimeKind.Utc);
        private static readonly IntPtr Main = new(1), Question = new(2), Other = new(3);

        private static LauncherWindow Window(IntPtr hwnd, double seen, uint pid = 10, double wait = 15) =>
            new(hwnd, pid, Start.AddSeconds(seen), TimeSpan.FromSeconds(wait));

        private static IntPtr? At(double seconds, params LauncherWindow[] windows) => LauncherWindows.ToOffer(windows, Start.AddSeconds(seconds));

        [Fact]
        public void ALaunchersWindowIsOfferedOnceItHasBeenUpAWhile()
        {
            Assert.Null(At(15));
            Assert.Null(At(15, Window(Main, 0)));
            Assert.Equal(Main, At(15.1, Window(Main, 0)));
        }

        [Fact]
        public void TheQuestionIsOfferedRatherThanTheMainWindowThatWasUpBeforeIt()
        {
            // Steam's main window from the start, "Play anyway" six seconds in: Y shows the question as soon as anything is offered.
            Assert.Equal(Question, At(15.1, Window(Main, 0), Window(Question, 6)));
            Assert.Equal(Question, At(15.1, Window(Question, 6), Window(Main, 0)));
            Assert.Equal(Question, At(40, Window(Main, 0), Window(Question, 6)));
        }

        [Fact]
        public void AWindowThatJustOpenedWaitsAMoment()
        {
            Assert.Equal(Main, At(16, Window(Main, 0), Window(Question, 14)));
            Assert.Equal(Question, At(17.1, Window(Main, 0), Window(Question, 14)));
        }

        [Fact]
        public void AnotherProgramsNewerWindowStillHasToWaitItsOwnTime()
        {
            Assert.Equal(Main, At(16, Window(Main, 0), Window(Other, 6, pid: 11)));
            Assert.Equal(Other, At(21.1, Window(Main, 0), Window(Other, 6, pid: 11)));
            // The game's own launcher is offered sooner than a store client.
            Assert.Equal(Other, At(5, Window(Main, 0), Window(Other, 1, pid: 11, wait: 3)));
        }

        [Fact]
        public void ThePlayerGoingToAnOfferedLauncherIsTold()
        {
            var at = new LauncherSwitch();
            Assert.False(at.Went(offered: false, inFront: false));
            Assert.False(at.Went(offered: true, inFront: false));
            Assert.True(at.Went(offered: true, inFront: true));
            Assert.False(at.Went(offered: true, inFront: true)); // told once
            Assert.False(at.Went(offered: true, inFront: false));
            Assert.True(at.Went(offered: true, inFront: true));  // back to the loading screen, then to the launcher again
        }

        [Fact]
        public void ALauncherThatTookTheFrontItselfIsNotThePlayerGoingThere()
        {
            var at = new LauncherSwitch();
            Assert.False(at.Went(offered: false, inFront: true)); // it opened in front, before it was offered
            Assert.False(at.Went(offered: true, inFront: true));
            Assert.False(at.Went(offered: true, inFront: false)); // Task View
            Assert.True(at.Went(offered: true, inFront: true));   // the player picked it there
        }

        [Fact]
        public void ComingBackFromAShownLauncherIsNotGoingThereAgain()
        {
            var at = new LauncherSwitch();
            at.Went(offered: true, inFront: false);
            at.Shown(); // Y
            Assert.False(at.Went(offered: true, inFront: true)); // Y again: the loading screen is up, the front not back yet
            Assert.False(at.Went(offered: true, inFront: false));
            Assert.True(at.Went(offered: true, inFront: true));
        }

        [Fact]
        public void ALauncherThatComesToTheFrontAsItIsOfferedIsNotThePlayerGoingThere()
        {
            var at = new LauncherSwitch();
            Assert.False(at.Went(offered: false, inFront: false));
            Assert.False(at.Went(offered: true, inFront: true));
        }
    }
}
