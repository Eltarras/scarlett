using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>
    /// The regions of the screens that have no layout yet (the Library, Game Pass, the Store, Friends and every other
    /// tab), written here so they join the one cursor (<see cref="FocusManager"/>) as Home does from its layout. This is
    /// scaffolding: each screen's regions and moves move into its own layout when that screen gets one, and this file goes.
    /// The moves are the ones the shell's own code made before (docs/layout-renderer.md, section 7). A move a screen
    /// doesn't name goes on from the frame's content, so Up from the top of a screen reaches the header that way.
    /// </summary>
    internal static class ScreenRegions
    {
        /// <summary>The screen's content (the grid, the list): where every screen starts.</summary>
        public const string Main = "main";

        /// <summary>The search bar above the content (the Library, Game Pass and the Store).</summary>
        public const string Search = "search";

        /// <summary>The Library's rail of sections, left of its grid.</summary>
        public const string Rail = "rail";

        /// <summary>A screen that is all content: Friends, and every tab not named here. One graph serves them all.</summary>
        public static readonly FocusGraph Plain = new(new[] { Region(Main) }, Main);

        /// <summary>
        /// A screen with a search bar above its content (Game Pass, the Store): Up from the top of the content goes onto
        /// the bar while it shows; Down and B from the bar come back. <paramref name="searchShowing"/> says whether the bar
        /// is on screen; without it, it always is.
        /// </summary>
        public static FocusGraph Searchable(Func<bool>? searchShowing = null) =>
            new(new[]
            {
                Region(Main, ("up", Search)),
                Region(Search, ("down", Main), ("back", Main)),
            }, Main, showing: searchShowing == null ? null : id => id != Search || searchShowing());

        /// <summary>
        /// The Library: as <see cref="Searchable"/>, with its rail of sections on the left. Left from the content goes onto
        /// the rail; Right (and A, which the shell sends the same way) and B come back. The bar hides in Downloads.
        /// </summary>
        public static FocusGraph Library(Func<bool> searchShowing) =>
            new(new[]
            {
                Region(Main, ("up", Search), ("left", Rail)),
                Region(Search, ("down", Main), ("back", Main)),
                Region(Rail, ("right", Main), ("back", Main)),
            }, Main, showing: id => id != Search || searchShowing());

        private static FocusRegion Region(string id, params (string Move, string To)[] moves)
        {
            var named = new Dictionary<string, IReadOnlyList<MoveTarget>>(StringComparer.Ordinal);
            foreach (var (move, to) in moves) named[move] = new[] { new MoveTarget(to) };
            return new FocusRegion(id, null, named);
        }
    }
}
