namespace Scarlett.Layout
{
    /// <summary>
    /// Where a label goes that belongs to the picked tile of the Home row. A game's picture has its logo anywhere, so no
    /// part of the tile is free for it; but the picked tile is taller than those beside it, and that leaves room next to it.
    /// </summary>
    internal static class HomeRowBeside
    {
        /// <summary>
        /// The label's left and top, from the picked tile's own: over the next tile, or over the one before where the
        /// screen ends (<paramref name="roomRight"/>, <paramref name="roomLeft"/>: from the tile to the screen's edges).
        /// Where neither has room for it, in the tile's lower corner.
        /// </summary>
        /// <param name="restingHeight">The height of the tiles beside it.</param>
        /// <param name="taken">What the row itself shows there: the picked tile's title, in a layout with one.</param>
        /// <param name="hangs">The tiles share their top edge, so the room is at the bottom.</param>
        public static (double X, double Y) Place(double tileWidth, double tileHeight, double restingHeight, double width, double height,
            double gap, double inset, double roomLeft, double roomRight, double taken = 0, bool hangs = false)
        {
            double y = hangs ? tileHeight - height : 0;
            if (height + LeastGap <= tileHeight - restingHeight - taken)
            {
                if (gap + width <= roomRight) return (tileWidth + gap, y);
                if (gap + width <= roomLeft) return (-gap - width, y);
            }
            return (inset, tileHeight - inset - height);
        }

        /// <summary>Between the label and the tile under it, at least.</summary>
        private const double LeastGap = 2;
    }
}
