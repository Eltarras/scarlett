namespace Scarlett.Layout
{
    /// <summary>
    /// How the frame around Home's selected tile gets to where that tile will rest. It never chases a tile that is still
    /// growing, so between two tiles of one size it keeps its size and only slides.
    /// </summary>
    internal enum HomeRowRingMove
    {
        /// <summary>It is there, or on its way there already.</summary>
        Stay,
        /// <summary>There at once: nothing may move, or it wasn't on screen.</summary>
        Jump,
        /// <summary>With the row a finger drags, on top of whatever else it does.</summary>
        Carry,
        /// <summary>Straight there, at the ring's own pace.</summary>
        Glide,
        /// <summary>The same tile, which the row scrolls elsewhere: at the scroll's pace, so the two stay together.</summary>
        Scroll,
    }

    internal static class HomeRowRingMoves
    {
        /// <param name="snap">Nothing eases: Reduce motion, or a row just built.</param>
        /// <param name="shown">The ring has been placed, and the row had the cursor then: it is on screen.</param>
        /// <param name="dragging">A finger is dragging the row.</param>
        /// <param name="tilesMove">A tile started to grow or shrink just now.</param>
        /// <param name="sameTile">The selected tile rests at the same place and size in the row as when the ring was last moved.</param>
        /// <param name="samePlace">And that is the same place on screen.</param>
        public static HomeRowRingMove For(bool snap, bool shown, bool dragging, bool tilesMove, bool sameTile, bool samePlace) =>
            snap || !shown ? HomeRowRingMove.Jump
            // Started afresh on every move of the finger, a glide left the ring far behind its tile.
            : dragging && sameTile && !tilesMove ? HomeRowRingMove.Carry
            : samePlace ? HomeRowRingMove.Stay
            : sameTile ? HomeRowRingMove.Scroll
            : HomeRowRingMove.Glide;
    }
}
