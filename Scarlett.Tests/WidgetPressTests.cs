using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class WidgetPressTests
    {
        [Fact]
        public void APressWithGameBarOffScreenOpensGameBarFirst()
        {
            // At Scarlett's home, and in a game: the link alone would start the widget without showing Game Bar.
            Assert.Equal(WidgetPressStep.OpenGameBar, WidgetPress.Decide(opening: false, gameBarInFront: false, widgetAlive: false, scarlettInFront: true));
            Assert.Equal(WidgetPressStep.OpenGameBar, WidgetPress.Decide(opening: false, gameBarInFront: false, widgetAlive: false, scarlettInFront: false));
        }

        [Fact]
        public void APressWhileGameBarShowsOnlySendsTheLink()
        {
            // Win+G is a toggle: sent now it would close Game Bar.
            Assert.Equal(WidgetPressStep.SendLink, WidgetPress.Decide(opening: false, gameBarInFront: true, widgetAlive: false, scarlettInFront: false));
            Assert.Equal(WidgetPressStep.SendLink, WidgetPress.Decide(opening: false, gameBarInFront: true, widgetAlive: true, scarlettInFront: false));
        }

        [Fact]
        public void ALiveWidgetCountsAsGameBarShowingUnlessScarlettIsBackInFront()
        {
            Assert.Equal(WidgetPressStep.SendLink, WidgetPress.Decide(opening: false, gameBarInFront: false, widgetAlive: true, scarlettInFront: false));
            // Game Bar was just closed over Scarlett: the widget's last report is still fresh, but Game Bar is gone.
            Assert.Equal(WidgetPressStep.OpenGameBar, WidgetPress.Decide(opening: false, gameBarInFront: false, widgetAlive: true, scarlettInFront: true));
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        public void PressesWhileGameBarIsOpeningAreIgnored(bool gameBarInFront, bool widgetAlive, bool scarlettInFront)
        {
            // Mashing the button must not send Win+G twice and close what the first press opened.
            Assert.Equal(WidgetPressStep.Ignore, WidgetPress.Decide(opening: true, gameBarInFront, widgetAlive, scarlettInFront));
        }

        [Fact]
        public void TheWaitEndsWhenGameBarShowsOrTakesTooLong()
        {
            Assert.False(WidgetPress.WaitOver(gameBarInFront: false, widgetReported: false, waitedMs: 0));
            Assert.False(WidgetPress.WaitOver(gameBarInFront: false, widgetReported: false, waitedMs: WidgetPress.GameBarWaitMs - 1));
            Assert.True(WidgetPress.WaitOver(gameBarInFront: true, widgetReported: false, waitedMs: 100));
            Assert.True(WidgetPress.WaitOver(gameBarInFront: false, widgetReported: true, waitedMs: 100));
            Assert.True(WidgetPress.WaitOver(gameBarInFront: false, widgetReported: false, waitedMs: WidgetPress.GameBarWaitMs));
        }

        [Theory]
        [InlineData("GameBar", true)]
        [InlineData("GameBarFTServer", true)]
        [InlineData("XboxGameBarWidgets", true)]
        [InlineData("ScarlettWidget", true)]
        [InlineData("Scarlett", false)]
        [InlineData("explorer", false)]
        [InlineData("(none)", false)]
        [InlineData(null, false)]
        public void GameBarAndItsWidgetsAreRecognised(string? processName, bool expected) =>
            Assert.Equal(expected, WidgetPress.IsGameBar(processName));
    }
}
