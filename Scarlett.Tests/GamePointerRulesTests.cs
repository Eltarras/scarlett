using Scarlett.Services;
using Scarlett.Services.MouseControls;
using Xunit;

namespace Scarlett.Tests
{
    public class GamePointerRulesTests
    {
        private const long Long = 60_000;
        private static readonly GamePointerFacts Fine = new(true, UpdateChannel.Experimental, Game: true, MouseControlsAllowed.Yes,
            Administrator: false, ControllerIsMouse: false, Sleeping: false);

        private static PointerLook At(int x, int y = 500, bool showing = true, long input = Long, long gyro = Long) => new(showing, x, y, input, gyro);

        private static GamePointerRules HiddenAt(int x)
        {
            var rules = new GamePointerRules();
            Assert.False(rules.ControllerUsed(At(x), 0));
            Assert.True(rules.ControllerUsed(At(x), GamePointerRules.StillMs));
            Assert.True(rules.Hidden);
            return rules;
        }

        [Fact]
        public void MayHideOverACheckedGame() => Assert.Equal(GamePointerOff.No, GamePointerRules.Why(Fine));

        [Fact]
        public void IsOnTheExperimentalChannelOnlyAndOnlyWhenChosen()
        {
            Assert.Equal(GamePointerOff.NotChosen, GamePointerRules.Why(Fine with { Channel = UpdateChannel.Stable }));
            Assert.Equal(GamePointerOff.NotChosen, GamePointerRules.Why(Fine with { Chosen = false }));
        }

        [Fact]
        public void StaysOffWithAntiCheatAndWhereItCantBeChecked()
        {
            Assert.Equal(GamePointerOff.AntiCheat, GamePointerRules.Why(Fine with { Allowed = MouseControlsAllowed.AntiCheat }));
            Assert.Equal(GamePointerOff.Unchecked, GamePointerRules.Why(Fine with { Allowed = MouseControlsAllowed.Unchecked }));
            Assert.Equal(GamePointerOff.Looking, GamePointerRules.Why(Fine with { Allowed = null }));
        }

        [Fact]
        public void StaysOffElsewhere()
        {
            Assert.Equal(GamePointerOff.NoGame, GamePointerRules.Why(Fine with { Game = false }));
            Assert.Equal(GamePointerOff.Sleeping, GamePointerRules.Why(Fine with { Sleeping = true }));
            Assert.Equal(GamePointerOff.ControllerIsMouse, GamePointerRules.Why(Fine with { ControllerIsMouse = true }));
            Assert.Equal(GamePointerOff.Administrator, GamePointerRules.Why(Fine with { Administrator = true }));
            Assert.Equal(GamePointerOff.Administrator, GamePointerRules.Why(Fine with { Administrator = null }));
        }

        [Theory]
        [InlineData(GamePointerOff.AntiCheat, "HidePointerInGamesAntiCheat0")]
        [InlineData(GamePointerOff.Unchecked, "HidePointerInGamesUnchecked0")]
        [InlineData(GamePointerOff.No, null)]
        [InlineData(GamePointerOff.Looking, null)]
        [InlineData(GamePointerOff.ControllerIsMouse, null)]
        internal void SaysWhyWhereThePlayerCantSeeIt(GamePointerOff why, string? key) => Assert.Equal(key, GamePointerRules.NoteKey(why));

        [Fact]
        public void HidesOnceThePointerHasBeenStillForASecond()
        {
            var rules = new GamePointerRules();
            Assert.False(rules.ControllerUsed(At(500), 0));
            Assert.False(rules.ControllerUsed(At(500), GamePointerRules.StillMs - 1));
            Assert.True(rules.ControllerUsed(At(500), GamePointerRules.StillMs));
            Assert.False(rules.ControllerUsed(At(500), GamePointerRules.StillMs + 1)); // hidden already
        }

        [Fact]
        public void AMovingMouseStartsTheSecondOver()
        {
            var rules = new GamePointerRules();
            rules.ControllerUsed(At(500), 0);
            Assert.False(rules.ControllerUsed(At(560, input: 20), 900));
            Assert.False(rules.ControllerUsed(At(560), 1800));
            Assert.True(rules.ControllerUsed(At(560), 1900));
            Assert.False(rules.LeftAlone);
        }

        [Fact]
        public void LeavesAGameAloneThatShowsNoPointer()
        {
            var rules = new GamePointerRules();
            rules.ControllerUsed(At(500), 0);
            Assert.False(rules.ControllerUsed(At(500, showing: false), 2000));
            Assert.False(rules.ControllerUsed(At(500), 2500)); // shown again: a second from here
            Assert.True(rules.ControllerUsed(At(500), 3500));
        }

        [Fact]
        public void MovementBringsItBackAndJitterDoesnt()
        {
            var rules = HiddenAt(500);
            Assert.False(rules.Moved(At(501, input: 10), 1100, noticed: true));
            Assert.True(rules.Moved(At(503, input: 10), 1120, noticed: true));
            Assert.False(rules.Hidden);
        }

        [Fact]
        public void SlowMovementAddsUp()
        {
            var rules = HiddenAt(500);
            Assert.False(rules.Moved(At(502, input: 10), 1100, noticed: true));
            Assert.True(rules.Moved(At(504, input: 10), 5000, noticed: true));
        }

        [Fact]
        public void AMouseTheGamePutsBackEachTimeBringsItBackToo()
        {
            var rules = HiddenAt(500);
            Assert.False(rules.Moved(At(500, input: 5), 1100, noticed: true));
            Assert.False(rules.Moved(At(500, input: 5), 1110, noticed: true));
            Assert.True(rules.Moved(At(500, input: 5), 1120, noticed: true));
            Assert.False(rules.LeftAlone);
        }

        [Fact]
        public void AMovementWindowsDidntTellOfIsSeenAllTheSameAndAClickIsntOne()
        {
            var rules = HiddenAt(500);
            for (int i = 0; i < 10; i++) Assert.False(rules.Moved(At(500, input: 5), 1100 + 100 * i, noticed: false)); // clicks and keys
            Assert.True(rules.Moved(At(504, input: 5), 2100, noticed: false));
        }

        [Fact]
        public void TheGamePuttingItWhereItIsDoesNothing()
        {
            var rules = HiddenAt(500);
            for (int i = 0; i < 100; i++) Assert.False(rules.Moved(At(500), 1100 + i, noticed: true));
        }

        [Fact]
        public void GyroAimingNeitherShowsItNorKeepsItShown()
        {
            var rules = HiddenAt(500);
            Assert.False(rules.Moved(At(900, input: 0, gyro: 0), 1100, noticed: true));
            Assert.False(rules.Moved(At(901, input: 30, gyro: 200), 1300, noticed: true)); // from where gyro left it
            Assert.True(rules.Moved(At(905, input: 0, gyro: 400), 1500, noticed: true));

            rules = new GamePointerRules();
            rules.ControllerUsed(At(500), 0);
            Assert.False(rules.ControllerUsed(At(600, input: 0, gyro: 5), 500));
            Assert.True(rules.ControllerUsed(At(700, input: 0, gyro: 5), 1000));
        }

        [Fact]
        public void LeavesAGameAloneThatMovesThePointerWithTheController()
        {
            var rules = new GamePointerRules();
            for (int i = 0; i <= GamePointerRules.OwnMoves; i++) Assert.False(rules.ControllerUsed(At(500 + 40 * i), 500 * i));
            Assert.True(rules.LeftAlone);
            Assert.False(rules.ControllerUsed(At(700), 60_000));
        }

        [Fact]
        public void PuttingThePointerInTheMiddleOnceIsntThat()
        {
            var rules = HiddenAt(500);
            Assert.True(rules.Moved(At(960), 1100, noticed: true));
            Assert.False(rules.LeftAlone);
            Assert.True(rules.ControllerUsed(At(960), 2100)); // hidden again after its second
        }

        [Fact]
        public void AMenuNowAndThenThatPutsItInTheMiddleIsntEither()
        {
            var rules = HiddenAt(0);
            long now = 1000;
            for (int i = 1; i < 10; i++)
            {
                Assert.True(rules.Moved(At(100 * i), now += GamePointerRules.OwnMovesMs + 1, noticed: true));
                Assert.True(rules.ControllerUsed(At(100 * i), now += GamePointerRules.StillMs));
            }
            Assert.False(rules.LeftAlone);
        }

        [Fact]
        public void AMouseUsedWhileTheControllerLayIdleIsntTheGame()
        {
            var rules = new GamePointerRules();
            for (int i = 0; i < 10; i++) rules.ControllerUsed(At(100 * i, input: 4000), 5000 * i);
            Assert.False(rules.LeftAlone);
        }

        [Fact]
        public void HiddenAndMovedByTheGameThreeTimesIsLeftAlone()
        {
            var rules = HiddenAt(0);
            long now = 1000;
            for (int i = 1; ; i++)
            {
                Assert.True(rules.Moved(At(100 * i), now += 100, noticed: true));
                if (i == GamePointerRules.OwnMoves) break;
                Assert.True(rules.ControllerUsed(At(100 * i), now += GamePointerRules.StillMs));
            }
            Assert.True(rules.LeftAlone);
        }

        /// <summary>
        /// Clicks on a spot (Mouse controls) over a pointer that is hidden still: Scarlett sends them as mouse input, so they
        /// bring it back as a mouse would, and never count as the game moving it.
        /// </summary>
        [Fact]
        public void ClicksOnASpotBringItBackAndArentTheGame()
        {
            var rules = HiddenAt(500);
            var click = new SpotClick();
            long now = 1000;
            for (int i = 0; i < 2 * GamePointerRules.OwnMoves; i++)
            {
                now += 100;
                click.Start(0, target: (900, 500), from: (500, 500), now: now / 1000.0);
                Assert.True(rules.Moved(At(click.Target.X, input: 5), now, noticed: true));
                while (click.Step(now / 1000.0) != SpotStep.Back) now += 10;
                Assert.False(rules.ControllerUsed(At(click.From.X, input: 5), now)); // back where it was
                Assert.True(rules.ControllerUsed(At(click.From.X), now += GamePointerRules.StillMs));
            }
            Assert.False(rules.LeftAlone);
        }

        [Fact]
        public void AnotherWindowInFrontShowsItAndStartsOver()
        {
            var rules = HiddenAt(500);
            Assert.True(rules.Show());
            Assert.False(rules.Show());
            Assert.False(rules.Moved(At(900, input: 0), 1100, noticed: true));
            Assert.False(rules.ControllerUsed(At(500), 5000));
            Assert.True(rules.ControllerUsed(At(500), 6000));
        }
    }
}
