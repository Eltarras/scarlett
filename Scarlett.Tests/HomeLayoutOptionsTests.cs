using Scarlett.Layout;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HomeLayoutOptionsTests
    {
        [Fact]
        public void QuickResumePanelKeepsTheDefaultAboveRowFit()
        {
            var fit = HomeQuickResumePanelLayout.Fit(
                panelTop: 140, listTop: 190, rowTop: 760, rowBottom: 990, aboveRowBottom: 720, footerTop: 1040, placeBelowRow: false);

            Assert.Equal(0, fit.OffsetY);
            Assert.Equal(516, fit.ListMaxHeight);
        }

        [Fact]
        public void QuickResumePanelMovesBelowATopRowAndFitsBeforeTheFooter()
        {
            var fit = HomeQuickResumePanelLayout.Fit(
                panelTop: 40, listTop: 90, rowTop: 120, rowBottom: 352, aboveRowBottom: 108, footerTop: 1020, placeBelowRow: true);

            Assert.Equal(326, fit.OffsetY);
            Assert.Equal(590, fit.ListMaxHeight);
        }

        [Fact]
        public void QuickResumePanelAlreadyBelowTheRowUsesTheRemainingSpace()
        {
            var fit = HomeQuickResumePanelLayout.Fit(
                panelTop: 875, listTop: 910, rowTop: 120, rowBottom: 352, aboveRowBottom: 108, footerTop: 1020, placeBelowRow: true);

            Assert.Equal(0, fit.OffsetY);
            Assert.Equal(96, fit.ListMaxHeight);
        }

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
