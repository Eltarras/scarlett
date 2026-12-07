using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class WidgetPressTests
    {
        [Fact]
        public void APressWithoutTheWidgetOnScreenOpensGameBar()
        {
            // The link alone would start the widget without showing Game Bar.
            Assert.Equal(WidgetPressStep.OpenGameBar, WidgetPress.Decide(busy: false, widgetShowing: false, gameBarInFront: false));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APressOverTheVisibleWidgetLeavesItOpen(bool gameBarInFront)
        {
            // Win+G is a toggle: sent now it would close Game Bar. In Xbox mode the foreground window stays Scarlett's
            // while Game Bar is open, so only the widget's own report says it is on screen.
            Assert.Equal(WidgetPressStep.KeepOpen, WidgetPress.Decide(busy: false, widgetShowing: true, gameBarInFront));
        }

        [Fact]
        public void GameBarInFrontOnSomethingElseGetsTheLink() =>
            Assert.Equal(WidgetPressStep.SendLink, WidgetPress.Decide(busy: false, widgetShowing: false, gameBarInFront: true));

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void PressesWhileOneIsBeingSettledAreIgnored(bool widgetShowing, bool gameBarInFront)
        {
            // Mashing the button must not send Win+G twice and close what the first press opened.
            Assert.Equal(WidgetPressStep.Ignore, WidgetPress.Decide(busy: true, widgetShowing, gameBarInFront));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(900, true)]
        [InlineData(1499, true)]
        [InlineData(1500, false)]
        [InlineData(60000, false)]
        [InlineData(-5, false)]         // a report "from the future": not trusted
        [InlineData(double.MaxValue, false)] // never reported
        public void TheWidgetIsOnScreenWhileItsReportsAreRecent(double msSinceReport, bool expected) =>
            Assert.Equal(expected, WidgetPress.WidgetShowing(msSinceReport));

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
