using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowModeRulesTests
    {
        private static readonly ScreenBox Monitor = new(0, 0, 2560, 1400), Tv = new(2560, 0, 3840, 2160);

        [Fact]
        public void OnlyOnALivingRoomPcOnTheExperimentalChannelOutsideXboxMode()
        {
            Assert.True(WindowModeRules.Offered(experimental: true, livingRoom: true, onboarded: true, xboxModeOn: false));
            Assert.False(WindowModeRules.Offered(false, true, true, false));
            Assert.False(WindowModeRules.Offered(true, false, true, false));
            Assert.False(WindowModeRules.Offered(true, true, false, false));
            Assert.False(WindowModeRules.Offered(true, true, true, true));
        }

        [Fact]
        public void FullScreenIsWhatNothingSavedMeans()
        {
            Assert.Equal(OpensIn.FullScreen, WindowModeRules.Read(null));
            Assert.Equal(OpensIn.FullScreen, WindowModeRules.Read("something newer"));
            Assert.Null(WindowModeRules.Saved(OpensIn.FullScreen));
            foreach (var choice in System.Enum.GetValues<OpensIn>()) Assert.Equal(choice, WindowModeRules.Read(WindowModeRules.Saved(choice)));
        }

        [Theory]
        [InlineData(0, true, null, false)]        // full screen, whatever it was left in
        [InlineData(1, false, null, true)]
        [InlineData(1, false, "library", true)]
        [InlineData(1, false, "system", false)]   // a place only full screen has
        [InlineData(2, true, "home", true)]
        [InlineData(2, false, "home", false)]
        public void StartsInTheWindowOnlyWhenChosen(int choice, bool leftInWindow, string? tab, bool window)
        {
            Assert.Equal(window, WindowModeRules.StartsInWindow(true, (OpensIn)choice, leftInWindow, tab));
            Assert.False(WindowModeRules.StartsInWindow(false, (OpensIn)choice, leftInWindow, tab));
        }

        [Theory]
        [InlineData(0, false, "home", false)]     // full screen on the desktop: as it was
        [InlineData(0, true, "home", true)]       // it was in the window before Xbox mode
        [InlineData(0, true, null, true)]
        [InlineData(0, true, "system", false)]    // a place only full screen has
        [InlineData(1, false, "home", true)]      // started in Xbox mode, and the window is what is chosen for the desktop
        [InlineData(2, false, "home", false)]
        public void ComesBackToTheDesktopAsItWasThere(int choice, bool wasInWindow, string? tab, bool window)
        {
            Assert.Equal(window, WindowModeRules.ReturnsToWindow(true, (OpensIn)choice, false, wasInWindow, tab));
            Assert.False(WindowModeRules.ReturnsToWindow(false, (OpensIn)choice, false, wasInWindow, tab));
        }

        [Fact]
        public void ClosingAsksOnlyWhileAGameIsOpen()
        {
            Assert.Equal(WindowClose.Close, WindowModeRules.OnClose(gameOpen: false));
            Assert.Equal(WindowClose.AskFirst, WindowModeRules.OnClose(gameOpen: true));
        }

        [Fact]
        public void TheFirstWindowIsInTheMiddleOfItsDisplay()
        {
            Assert.Equal(new ScreenBox(690, 320, 1180, 760), WindowModeRules.Place(null, [Monitor, Tv], Monitor, 1));
            // At 200 % it would be nearly the whole display: 85 % of it, but no less than the smallest size.
            Assert.Equal(new ScreenBox(192, 100, 2176, 1200), WindowModeRules.Place(null, [Monitor], Monitor, 2));
        }

        [Fact]
        public void ItComesBackWhereItWas()
        {
            var saved = new WindowPlace { X = 3000, Y = 200, Width = 1400, Height = 900 };
            Assert.Equal(new ScreenBox(3000, 200, 1400, 900), WindowModeRules.Place(saved, [Monitor, Tv], Monitor, 1));
            // Its display is gone: the middle of the main one.
            Assert.Equal(new ScreenBox(690, 320, 1180, 760), WindowModeRules.Place(saved, [Monitor], Monitor, 1));
        }

        [Fact]
        public void ATitleBarOutOfReachDoesNotComeBack()
        {
            // Above the display's top edge: pulled down, so it can be taken hold of.
            Assert.Equal(new ScreenBox(100, 0, 1200, 800),
                WindowModeRules.Place(new WindowPlace { X = 100, Y = -10, Width = 1200, Height = 800 }, [Monitor], Monitor, 1));
            // Only a sliver left on the display.
            Assert.Equal(new ScreenBox(690, 320, 1180, 760),
                WindowModeRules.Place(new WindowPlace { X = 2540, Y = 100, Width = 1200, Height = 800 }, [Monitor], Monitor, 1));
        }

        [Fact]
        public void ASavedSizeFitsTheDisplayAndTheSmallestSize()
        {
            var place = WindowModeRules.Place(new WindowPlace { X = 0, Y = 0, Width = 5000, Height = 100 }, [Monitor], Monitor, 1);
            Assert.Equal(new ScreenBox(0, 0, 2560, 600), place);
        }
    }
}
