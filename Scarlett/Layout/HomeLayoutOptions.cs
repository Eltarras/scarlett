using System;

namespace Scarlett.Layout
{
    internal enum HomeQuickResumeLabels { Top, Bottom, Hidden }

    /// <summary>Optional Home-specific behavior in a layout file. Missing fields keep Scarlett's existing behavior.</summary>
    internal sealed record HomeLayoutOptions
    {
        public static readonly HomeLayoutOptions Default = new();

        public bool IsSpecified { get; init; }
        public HomeQuickResumeLabels QuickResumeLabels { get; init; } = HomeQuickResumeLabels.Top;

        public bool ShowsRowLabels(int quickResumeInRow) =>
            quickResumeInRow > 0 && QuickResumeLabels != HomeQuickResumeLabels.Hidden;

        public bool ReservesRowLabelSpace(bool showsQuickResumeLabels, bool hasOtherGroupLabels) =>
            showsQuickResumeLabels || hasOtherGroupLabels;

        public double RowLabelsTop(double tileTop, double tileHeight, double gap) =>
            QuickResumeLabels == HomeQuickResumeLabels.Bottom ? tileTop + tileHeight + gap : 0;
    }

    internal readonly record struct HomeQuickResumePanelFit(double OffsetY, double ListMaxHeight);

    internal static class HomeQuickResumePanelLayout
    {
        public const double Gap = 14;

        public static HomeQuickResumePanelFit Fit(double panelTop, double listTop, double rowTop, double rowBottom,
            double aboveRowBottom, double footerTop, bool placeBelowRow)
        {
            bool panelMustBeBelowRow = listTop < rowBottom && (placeBelowRow || listTop >= rowTop);
            double offset = panelMustBeBelowRow
                ? Math.Max(0, rowBottom + Gap - panelTop)
                : 0;
            double adjustedListTop = listTop + offset;
            double bottom = adjustedListTop >= rowBottom ? footerTop : aboveRowBottom;
            return new HomeQuickResumePanelFit(offset, Math.Max(0, bottom - Gap - adjustedListTop));
        }
    }
}
