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
        public void APressOverAnOpenGameBarOnlySendsTheLink()
        {
            // Win+G is a toggle: sent now it would close Game Bar. The link moves it to Scarlett's widget.
            Assert.Equal(WidgetPressStep.SendLink, WidgetPress.Decide(busy: false, gameBarShowing: true));
        }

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
