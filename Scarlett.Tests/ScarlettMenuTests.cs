using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class ScarlettMenuTests
    {
        [Fact]
        public void OverAGameTheMenuHasEveryTabAndOpensOnTheGame()
        {
            Assert.Equal(new[] { MenuTab.Game, MenuTab.Performance, MenuTab.Display, MenuTab.System, MenuTab.Controller }, ScarlettMenu.Tabs(home: false));
            Assert.Equal(MenuTab.Game, ScarlettMenu.Opening(home: false));
        }

        [Fact]
        public void OverHomeThereIsNoGameTabAndItOpensOnSystem()
        {
            // System holds what the View button's panel had: power and Settings.
            Assert.Equal(new[] { MenuTab.Performance, MenuTab.Display, MenuTab.System, MenuTab.Controller }, ScarlettMenu.Tabs(home: true));
            Assert.Equal(MenuTab.System, ScarlettMenu.Opening(home: true));
        }

        [Fact]
        public void BumpersGoRoundTheEnds()
        {
            var home = ScarlettMenu.Tabs(home: true);
            Assert.Equal(MenuTab.Controller, ScarlettMenu.Next(home, MenuTab.System, +1));
            Assert.Equal(MenuTab.Performance, ScarlettMenu.Next(home, MenuTab.Controller, +1));
            Assert.Equal(MenuTab.Controller, ScarlettMenu.Next(home, MenuTab.Performance, -1));
            Assert.Equal(MenuTab.Display, ScarlettMenu.Next(home, MenuTab.System, -1));
            Assert.Equal(MenuTab.Game, ScarlettMenu.Next(ScarlettMenu.Tabs(home: false), MenuTab.Controller, +1));
        }

        [Fact]
        public void ATabTheListDoesntHaveStartsFromTheFirst() =>
            Assert.Equal(MenuTab.Performance, ScarlettMenu.Next(ScarlettMenu.Tabs(home: true), MenuTab.Game, +1));

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void AnOpenMenuClosesWhateverIsInFront(bool scarlettInFront, bool fromButton) =>
            Assert.Equal(MenuRequestStep.CloseMenu, ScarlettMenu.Decide(menuOpen: true, gameStarting: false, inGameMenu: true,
                gameInFront: !scarlettInFront, scarlettInFront, fromButton));

        [Fact]
        public void AGameInFrontGetsTheMenuWhenTheInGameMenuIsOn()
        {
            Assert.Equal(MenuRequestStep.OpenGameMenu, ScarlettMenu.Decide(false, false, inGameMenu: true, gameInFront: true, scarlettInFront: false, openWidgetInLauncher: true));
            Assert.Equal(MenuRequestStep.OpenWidget, ScarlettMenu.Decide(false, false, inGameMenu: false, gameInFront: true, scarlettInFront: false, openWidgetInLauncher: true));
            Assert.Equal(MenuRequestStep.ReturnHome, ScarlettMenu.Decide(false, false, inGameMenu: false, gameInFront: true, scarlettInFront: false, openWidgetInLauncher: false));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ScarlettInFrontGetsTheMenuOverHomeWhateverTheSettingAndButton(bool inGameMenu, bool fromButton) =>
            Assert.Equal(MenuRequestStep.OpenHomeMenu, ScarlettMenu.Decide(false, false, inGameMenu, gameInFront: false, scarlettInFront: true, fromButton));

        [Fact]
        public void WhileAGameStartsTheButtonWaitsAsBefore()
        {
            // The launch screen is Scarlett's own, but a press then is for the game that is starting, not Home.
            Assert.Equal(MenuRequestStep.Ignore, ScarlettMenu.Decide(false, gameStarting: true, inGameMenu: true, gameInFront: false, scarlettInFront: true, openWidgetInLauncher: true));
            Assert.Equal(MenuRequestStep.Ignore, ScarlettMenu.Decide(false, gameStarting: true, inGameMenu: true, gameInFront: false, scarlettInFront: true, openWidgetInLauncher: false));
            Assert.Equal(MenuRequestStep.OpenWidget, ScarlettMenu.Decide(false, gameStarting: true, inGameMenu: false, gameInFront: false, scarlettInFront: true, openWidgetInLauncher: true));
            Assert.Equal(MenuRequestStep.ReturnHome, ScarlettMenu.Decide(false, gameStarting: true, inGameMenu: true, gameInFront: false, scarlettInFront: false, openWidgetInLauncher: false));
        }

        [Fact]
        public void AnotherAppInFrontOpensTheWidgetOrGoesHome()
        {
            Assert.Equal(MenuRequestStep.OpenWidget, ScarlettMenu.Decide(false, false, inGameMenu: true, gameInFront: false, scarlettInFront: false, openWidgetInLauncher: true));
            Assert.Equal(MenuRequestStep.ReturnHome, ScarlettMenu.Decide(false, false, inGameMenu: true, gameInFront: false, scarlettInFront: false, openWidgetInLauncher: false));
        }
    }
}
