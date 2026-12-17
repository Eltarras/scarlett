using System;

namespace Scarlett.Layout
{
    internal enum HomeQuickResumeLabels { Top, Bottom, Hidden }

    internal enum HomeQuickResumeSlot { Inline, Outside }

    /// <summary>Optional Home-specific behavior in a layout file. Missing fields keep Scarlett's existing behavior.</summary>
    internal sealed record HomeLayoutOptions
    {
        public static readonly HomeLayoutOptions Default = new();

        public bool IsSpecified { get; init; }
        public HomeQuickResumeLabels QuickResumeLabels { get; init; } = HomeQuickResumeLabels.Top;
        public HomeQuickResumeSlot QuickResumeSlot { get; init; } = HomeQuickResumeSlot.Inline;

        public bool KeepsRecentGamesInRow => QuickResumeSlot == HomeQuickResumeSlot.Outside;

        public bool ShowsRowLabels(int quickResumeInRow) =>
            quickResumeInRow > 0 && QuickResumeLabels != HomeQuickResumeLabels.Hidden;

        public bool ReservesRowLabelSpace(bool showsQuickResumeLabels, bool hasOtherGroupLabels) =>
            showsQuickResumeLabels || hasOtherGroupLabels;

        public double RowLabelsTop(double tileTop, double tileHeight, double gap) =>
            QuickResumeLabels == HomeQuickResumeLabels.Bottom ? tileTop + tileHeight + gap : 0;
    }
}
