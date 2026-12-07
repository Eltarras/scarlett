using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class WidgetPressTests
    {
        [Fact]
        public void APressWithGameBarOffScreenOpensIt()
        {
            // The link alone would pick the widget without showing Game Bar.
            Assert.Equal(WidgetPressStep.OpenGameBar, WidgetPress.Decide(busy: false, gameBarShowing: false));
        }

        [Fact]
        public void APressOverAnOpenGameBarClosesIt()
        {
            // As a second press closes the in-game menu.
            Assert.Equal(WidgetPressStep.CloseGameBar, WidgetPress.Decide(busy: false, gameBarShowing: true));
        }

        [Fact]
        public void AReportFromBeforeScarlettsOwnClosingPressSaysNothing()
        {
            // The widget reported half a second ago, but Scarlett closed Game Bar since: the next press opens it.
            Assert.False(WidgetPress.GameBarShowing(500, reportedSinceOwnClose: false));
            Assert.True(WidgetPress.GameBarShowing(500, reportedSinceOwnClose: true));
            Assert.False(WidgetPress.GameBarShowing(5000, reportedSinceOwnClose: true));
        }

        [Fact]
        public void TheCheckAfterAClosingPressLeavesRoomForOneReport() =>
            // The widget reports every second: a full second after the settle time must have passed before looking.
            Assert.True(WidgetPress.CloseCheckMs - WidgetPress.CloseSettleMs >= 1000);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PressesWhileOneIsBeingSettledAreIgnored(bool gameBarShowing)
        {
            // Mashing the button must not send Win+G twice and close what the first press opened.
            Assert.Equal(WidgetPressStep.Ignore, WidgetPress.Decide(busy: true, gameBarShowing));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(900, true)]
        [InlineData(1499, true)]
        [InlineData(1500, false)]
        [InlineData(60000, false)]
        [InlineData(-5, false)]         // a report "from the future": not trusted
        [InlineData(double.MaxValue, false)] // never reported
        public void GameBarIsOnScreenWhileTheWidgetsReportsAreRecent(double msSinceReport, bool expected) =>
            Assert.Equal(expected, WidgetPress.GameBarShowing(msSinceReport));

        [Fact]
        public void TheWaitEndsWhenTheWidgetReportsOrTakesTooLong()
        {
            Assert.False(WidgetPress.WaitOver(widgetReported: false, waitedMs: 0));
            Assert.False(WidgetPress.WaitOver(widgetReported: false, waitedMs: WidgetPress.GameBarWaitMs - 1));
            Assert.True(WidgetPress.WaitOver(widgetReported: true, waitedMs: 100));
            Assert.True(WidgetPress.WaitOver(widgetReported: false, waitedMs: WidgetPress.GameBarWaitMs));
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
