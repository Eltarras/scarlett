using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class HomeHoldRulesTests
    {
        // ── The focus after going Home ───────────────────────────────────

        [Theory]
        [InlineData((int)HomeFront.Game)]
        [InlineData((int)HomeFront.GameBar)]
        public void TheFocusIsAskedForAgainWhileTheGameOrGameBarHasIt(int front)
        {
            Assert.Equal(HomeRetake.Retake, HomeHoldRules.NextRetake((HomeFront)front, 0, 0, gameTakesScreen: false));
        }

        [Theory]
        [InlineData((int)HomeFront.None)]
        [InlineData((int)HomeFront.Scarlett)]
        [InlineData((int)HomeFront.ScarlettOther)]
        [InlineData((int)HomeFront.Passing)]
        public void ScarlettInFrontIsStillWatched(int front)
        {
            // Game Bar can hand the focus back to the game a moment after Scarlett had it.
            Assert.Equal(HomeRetake.Wait, HomeHoldRules.NextRetake((HomeFront)front, 600, 0, gameTakesScreen: false));
        }

        [Fact]
        public void AnotherAppInFrontIsThePlayersDoing()
        {
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(HomeFront.Other, 0, 0, gameTakesScreen: false));
        }

        [Fact]
        public void AGameThatIsStartingOrWakingKeepsTheScreen()
        {
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(HomeFront.Game, 0, 0, gameTakesScreen: true));
        }

        [Fact]
        public void TheWatchEndsWithItsTimeOrItsTries()
        {
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(HomeFront.Game, HomeHoldRules.RetakeForMs, 0, gameTakesScreen: false));
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(HomeFront.Scarlett, HomeHoldRules.RetakeForMs, 0, gameTakesScreen: false));
            Assert.Equal(HomeRetake.Retake, HomeHoldRules.NextRetake(HomeFront.Game, 0, HomeHoldRules.MaxRetakes - 1, gameTakesScreen: false));
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(HomeFront.Game, 0, HomeHoldRules.MaxRetakes, gameTakesScreen: false));
        }

        // ── Whose window is in front ─────────────────────────────────────

        [Theory]
        [InlineData("ShellHost", "ShellUXFrameWindowClass", (int)HomeFront.Other)] // Task View, or another of Xbox mode's screens
        [InlineData("ShellHost", "ControlCenterWindow", (int)HomeFront.Passing)]   // Quick settings on the desktop
        [InlineData("TextInputHost", "", (int)HomeFront.Passing)]
        [InlineData("explorer", "Shell_TrayWnd", (int)HomeFront.Passing)]
        [InlineData("GameBar", "ApplicationFrameWindow", (int)HomeFront.GameBar)]
        [InlineData("chrome", "Chrome_WidgetWin_1", (int)HomeFront.Other)]
        [InlineData(null, null, (int)HomeFront.Other)]
        public void AProgramsWindowIsToldApart(string? process, string? windowClass, int front) =>
            Assert.Equal((HomeFront)front, HomeHoldRules.FrontOf(process, windowClass));

        [Fact]
        public void AHeldGameGoesOnInXboxModesTaskViewSoItCanBeChosenThere()
        {
            var front = HomeHoldRules.FrontOf("ShellHost", "ShellUXFrameWindowClass");
            Assert.False(HomeHoldRules.StaysHeld(pauseOn: true, front, retaking: false));
            // Opened just after going Home: Scarlett doesn't take the focus back from the game chosen in it.
            Assert.Equal(HomeRetake.Stop, HomeHoldRules.NextRetake(front, 600, 0, gameTakesScreen: false));
        }

        // ── Holding the game ─────────────────────────────────────────────

        private static bool MayHold(bool pauseOn = true, HomeFront front = HomeFront.Scarlett, bool menuOverGame = false,
            bool gameTakesScreen = false, bool asleep = false, bool desktopMode = false) =>
            HomeHoldRules.MayHold(pauseOn, front, menuOverGame, gameTakesScreen, asleep, desktopMode);

        [Fact]
        public void TheGameIsHeldWithScarlettInFront() => Assert.True(MayHold());

        [Fact]
        public void ThePauseSettingDecides() => Assert.False(MayHold(pauseOn: false));

        [Theory]
        [InlineData((int)HomeFront.None)]
        [InlineData((int)HomeFront.ScarlettOther)]
        [InlineData((int)HomeFront.GameBar)]
        [InlineData((int)HomeFront.Passing)]
        [InlineData((int)HomeFront.Game)]
        [InlineData((int)HomeFront.Other)]
        public void AGameIsNeverHeldBeforeScarlettReallyHasTheFocus(int front)
        {
            // Frozen with the focus still its own, nobody would read the controller.
            Assert.False(MayHold(front: (HomeFront)front));
        }

        [Fact]
        public void NoGameIsHeldUnderItsMenuWhileOneComesUpAsleepOrOnTheDesktop()
        {
            Assert.False(MayHold(menuOverGame: true));
            Assert.False(MayHold(gameTakesScreen: true));
            Assert.False(MayHold(asleep: true));
            Assert.False(MayHold(desktopMode: true));
        }

        // ── Letting it go ────────────────────────────────────────────────

        [Theory]
        [InlineData((int)HomeFront.Scarlett, true)]
        [InlineData((int)HomeFront.ScarlettOther, true)]
        [InlineData((int)HomeFront.GameBar, true)]
        [InlineData((int)HomeFront.Passing, true)]
        [InlineData((int)HomeFront.None, true)]
        [InlineData((int)HomeFront.Game, false)]
        [InlineData((int)HomeFront.Other, false)]
        public void AHeldGameGoesOnWhenItOrAnotherAppIsInFront(int front, bool stays)
        {
            Assert.Equal(stays, HomeHoldRules.StaysHeld(pauseOn: true, (HomeFront)front, retaking: false));
        }

        [Fact]
        public void AGameThatGotTheFocusBackStaysHeldWhileItIsTakenAgain()
        {
            Assert.True(HomeHoldRules.StaysHeld(pauseOn: true, HomeFront.Game, retaking: true));
            Assert.False(HomeHoldRules.StaysHeld(pauseOn: true, HomeFront.Other, retaking: true));
        }

        [Fact]
        public void TurningThePauseSettingOffLetsTheGameGo()
        {
            Assert.False(HomeHoldRules.StaysHeld(pauseOn: false, HomeFront.Scarlett, retaking: false));
        }

        // ── Which games were played ──────────────────────────────────────

        [Fact]
        public void OnlyAProcessThatHasBeenInFrontCounts()
        {
            var seen = new SeenInFront();
            seen.Add(10);
            Assert.True(seen.Contains(10));
            Assert.False(seen.Contains(11));
        }

        [Fact]
        public void AGameAskedToCloseCountsAgainOnlyOnceItIsBackInFront()
        {
            var seen = new SeenInFront();
            seen.Add(10);
            seen.Forget(new[] { 10, 12 });
            Assert.False(seen.Contains(10));
            seen.Add(10);
            Assert.True(seen.Contains(10));
        }

        [Fact]
        public void TheLongestUnseenIsDroppedFirst()
        {
            var seen = new SeenInFront();
            for (int pid = 1; pid <= SeenInFront.Most; pid++) seen.Add(pid);
            seen.Add(1); // in front again: now the latest
            seen.Add(100);
            Assert.True(seen.Contains(1));
            Assert.False(seen.Contains(2));
            Assert.True(seen.Contains(100));
        }
    }
}
