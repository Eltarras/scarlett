using System;

namespace Scarlett.Layout
{
    /// <summary>The scroll range and target for a Home row whose selected tile stays in one column.</summary>
    internal readonly record struct HomeRowScroll(double AnchorOffset, double Minimum, double Maximum)
    {
        public static HomeRowScroll Anchored(double rowWidth, double viewport, double anchorOffset, double focusedWidth)
        {
            if (viewport <= 0 || rowWidth < 0 || focusedWidth < 0) return default;

            anchorOffset = Math.Clamp(anchorOffset, 0, Math.Max(0, viewport - focusedWidth));
            double trailingSlack = Math.Max(0, viewport - anchorOffset - focusedWidth);
            return new HomeRowScroll(anchorOffset, -anchorOffset, Math.Max(-anchorOffset, rowWidth + trailingSlack - viewport));
        }

        public double For(double itemLeft) => Math.Clamp(itemLeft - AnchorOffset, Minimum, Maximum);
    }
}
