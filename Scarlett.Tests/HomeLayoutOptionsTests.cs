using Scarlett.Layout;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HomeLayoutOptionsTests
    {
        [Theory]
        [InlineData("Top", true, 0)]
        [InlineData("Bottom", true, 151)]
        [InlineData("Hidden", false, 0)]
        public void QuickResumeRowLabelsUseTheirConfiguredVisibilityAndPosition(string placement, bool visible, double top)
        {
            var options = HomeLayoutOptions.Default with { QuickResumeLabels = System.Enum.Parse<HomeQuickResumeLabels>(placement) };

            Assert.Equal(visible, options.ShowsRowLabels(2));
            Assert.Equal(top, options.RowLabelsTop(tileTop: 8, tileHeight: 135, gap: 8));
            Assert.Equal(visible, options.ReservesRowLabelSpace(options.ShowsRowLabels(2), hasOtherGroupLabels: false));
        }

        [Fact]
        public void HiddenQuickResumeLabelsOnlyReserveSpaceForOtherVisibleGroupLabels()
        {
            var options = HomeLayoutOptions.Default with { QuickResumeLabels = HomeQuickResumeLabels.Hidden };

            Assert.False(options.ReservesRowLabelSpace(options.ShowsRowLabels(2), hasOtherGroupLabels: false));
            Assert.True(options.ReservesRowLabelSpace(options.ShowsRowLabels(2), hasOtherGroupLabels: true));
        }
    }
}
