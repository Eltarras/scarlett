using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>How much of the card's width a tile on the Command Center board takes: one of its two columns, or both.</summary>
    internal enum TileSize { Normal, Wide }

    /// <summary>
    /// A quick tile as the catalogue (<see cref="GameMenuEntries.Tiles"/>) has it: its ID, whether it holds a value with a
    /// range (drawn Wide, a slider with a thumb; Normal, the value with a thin bar), and the size it takes when it is added
    /// to the board.
    /// </summary>
    internal sealed record GameMenuTile(string Id, bool Slider = false, TileSize Size = TileSize.Normal);

    /// <summary>A tile placed on the Command Center board, at a size.</summary>
    internal sealed record BoardTile(string Id, TileSize Size)
    {
        public bool Wide => Size == TileSize.Wide;
    }

    /// <summary>Where a tile showing on the board sits: its row, its first column and how many columns it spans.</summary>
    internal sealed record BoardCell(BoardTile Tile, int Row, int Column, int Span);

    /// <summary>
    /// The card's Command Center tab (Quick access beside a game or app, over Home and on the desktop) is a board of quick
    /// tiles, each once, at a size, in the player's order: one board everywhere, saved in Scarlett's settings
    /// (ScarlettSettingsData.CommandCenterTiles; none saved: <see cref="Default"/>). A tile that doesn't apply where the
    /// card is (no game in front for Game profile, no driver feature) hides itself and the others flow up; it keeps its
    /// place on the board. Everything here is a pure function over the board, so it is tested without XAML: resolving the
    /// saved board, what shows in a context, laying tiles into rows, and the edits (move, resize, remove, add, reset).
    /// </summary>
    internal static class CommandCenterBoard
    {
        /// <summary>The board is two columns across: a Normal tile takes one, a Wide one both.</summary>
        public const int Columns = 2;

        /// <summary>The place of the Add tile at the board's end while it is edited, for <see cref="Layout"/>: never a tile's ID.</summary>
        public const string AddSlot = "+add";

        /// <summary>
        /// The board as it comes, each setting once: Power wide (the mode, and the watts under it), then Brightness, Volume,
        /// Overlay, Frame rate limit, Refresh rate, RSR, FSR 4.1, AFMF, Game profile and Desktop controls, one column each.
        /// </summary>
        public static readonly IReadOnlyList<BoardTile> Default = new BoardTile[]
        {
            new(GameMenuViewModel.PowerTile, TileSize.Wide),
            new(GameMenuViewModel.BrightnessTile, TileSize.Normal),
            new(GameMenuViewModel.VolumeTile, TileSize.Normal),
            new(GameMenuViewModel.OverlayTile, TileSize.Normal),
            new(GameMenuViewModel.FrameLimitTile, TileSize.Normal),
            new(GameMenuViewModel.RefreshRateTile, TileSize.Normal),
            new(GameMenuViewModel.RsrTile, TileSize.Normal),
            new(GameMenuViewModel.Fsr4Tile, TileSize.Normal),
            new(GameMenuViewModel.FrameGenTile, TileSize.Normal),
            new(GameMenuViewModel.GameProfileTile, TileSize.Normal),
            new(GameMenuViewModel.DesktopControlsTile, TileSize.Normal),
        };

        /// <summary>The catalogue's tile with this ID, or null (a tile a later version removed).</summary>
        public static GameMenuTile? Find(string id) => GameMenuEntries.Tiles.FirstOrDefault(e => e.Id == id)?.Value;

        /// <summary>
        /// The board from what was saved: null (nothing saved) is <see cref="Default"/>; otherwise the saved tiles in their
        /// order, without IDs the catalogue doesn't have (a tile removed in a later version) and without a second copy of
        /// one. Tiles added to the catalogue since are not added: the player adds them.
        /// </summary>
        public static IReadOnlyList<BoardTile> Load(IEnumerable<BoardTile>? saved)
        {
            if (saved == null) return Default;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return saved.Where(t => !string.IsNullOrEmpty(t.Id) && Find(t.Id) != null && seen.Add(t.Id)).ToList();
        }

        /// <summary>What to save for <paramref name="board"/>: null while it is the default (so nothing is stored), otherwise the board.</summary>
        public static IReadOnlyList<BoardTile>? ToSaved(IReadOnlyList<BoardTile> board) => board.SequenceEqual(Default) ? null : board;

        /// <summary>
        /// The tiles of <paramref name="board"/> that show on the card in <paramref name="context"/> (quick or home) on
        /// <paramref name="device"/>, in the board's order, at their sizes: the others are hidden here only.
        /// </summary>
        public static IReadOnlyList<BoardTile> Shown(IReadOnlyList<BoardTile> board, GameMenuDevice device, string context)
        {
            var where = new GameMenuTileContext(device, context);
            return board.Where(t => GameMenuEntries.Tiles.FirstOrDefault(e => e.Id == t.Id) is { } entry && entry.Shows(where)).ToList();
        }

        /// <summary>
        /// The tiles <paramref name="shown"/> laid into rows <paramref name="columns"/> across, in order: a Normal tile takes
        /// the next cell, a Wide one a row of its own; a Normal tile that would be alone before a Wide one leaves the cell
        /// beside it empty.
        /// </summary>
        public static IReadOnlyList<BoardCell> Layout(IReadOnlyList<BoardTile> shown, int columns = Columns)
        {
            var cells = new List<BoardCell>(shown.Count);
            int cell = 0;
            foreach (var tile in shown)
            {
                int span = tile.Wide ? columns : 1;
                if (cell % columns + span > columns) cell += columns - cell % columns;
                cells.Add(new BoardCell(tile, cell / columns, cell % columns, span));
                cell += span;
            }
            return cells;
        }

        /// <summary>How many rows <paramref name="cells"/> take.</summary>
        public static int Rows(IReadOnlyList<BoardCell> cells) => cells.Count == 0 ? 0 : cells.Max(c => c.Row) + 1;

        /// <summary>
        /// The tiles that can be added: every one in the catalogue not on <paramref name="board"/> that applies on the card
        /// on <paramref name="device"/>, in the catalogue's order, including those that only show beside a game or app (Game
        /// profile, Desktop controls) wherever the board is being edited.
        /// </summary>
        public static IReadOnlyList<string> Addable(IReadOnlyList<BoardTile> board, GameMenuDevice device)
        {
            var anywhere = new GameMenuTileContext(device with { GameProfile = true, DesktopControls = true }, GameMenuViewModel.QuickContext);
            var on = board.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
            return GameMenuEntries.Tiles.Where(e => !on.Contains(e.Id) && e.Shows(anywhere)).OrderBy(e => e.Order).Select(e => e.Id).ToList();
        }

        /// <summary>
        /// <paramref name="id"/> one place earlier (<paramref name="dir"/> -1) or later (+1) among the tiles
        /// <paramref name="shown"/>: it changes places with the one there. Tiles hidden here keep their places on the board.
        /// The same board when it can't move (at an end, or not shown).
        /// </summary>
        public static IReadOnlyList<BoardTile> MoveBy(IReadOnlyList<BoardTile> board, IReadOnlyList<BoardTile> shown, string id, int dir)
        {
            int i = IndexOf(shown, id), j = i + Math.Sign(dir);
            if (i < 0 || dir == 0 || j < 0 || j >= shown.Count) return board;
            var order = shown.ToList();
            (order[i], order[j]) = (order[j], order[i]);
            return Reordered(board, shown, order);
        }

        /// <summary>
        /// <paramref name="id"/> into the row above (<paramref name="dir"/> -1) or below (+1) as the tiles
        /// <paramref name="shown"/> are laid out: a Normal tile to the column it is in (where that row has a tile there,
        /// else beside the nearest one), a Wide one to the start of the row above or the end of the row below. Tiles hidden
        /// here keep their places. The same board when there is no row that way.
        /// </summary>
        public static IReadOnlyList<BoardTile> MoveByRow(IReadOnlyList<BoardTile> board, IReadOnlyList<BoardTile> shown, string id, int dir, int columns = Columns)
        {
            int i = IndexOf(shown, id);
            if (i < 0 || dir == 0) return board;
            var cells = Layout(shown, columns);
            var from = cells[i];
            int row = from.Row + Math.Sign(dir);
            var there = cells.Select((c, k) => (Cell: c, Index: k)).Where(x => x.Cell.Row == row).ToList();
            if (there.Count == 0) return board;
            (BoardCell Cell, int Index) target;
            if (from.Span >= columns) target = dir > 0 ? there[^1] : there[0];
            else target = there.FirstOrDefault(x => x.Cell.Column <= from.Column && from.Column < x.Cell.Column + x.Cell.Span) is { Cell: not null } covering
                ? covering
                : there.OrderBy(x => Math.Abs(x.Cell.Column - from.Column)).First();
            var order = shown.ToList();
            order.RemoveAt(i);
            order.Insert(Math.Clamp(target.Index, 0, order.Count), shown[i]);
            return Reordered(board, shown, order);
        }

        /// <summary><paramref name="id"/> Normal if it is Wide, Wide if it is Normal.</summary>
        public static IReadOnlyList<BoardTile> ToggleSize(IReadOnlyList<BoardTile> board, string id) =>
            board.Select(t => t.Id == id ? t with { Size = t.Wide ? TileSize.Normal : TileSize.Wide } : t).ToList();

        /// <summary>The board without <paramref name="id"/>.</summary>
        public static IReadOnlyList<BoardTile> Remove(IReadOnlyList<BoardTile> board, string id) => board.Where(t => t.Id != id).ToList();

        /// <summary>
        /// <paramref name="id"/> added at the board's end at its catalogue size; the same board when it is on it already or
        /// the catalogue doesn't have it.
        /// </summary>
        public static IReadOnlyList<BoardTile> Add(IReadOnlyList<BoardTile> board, string id)
        {
            if (Find(id) is not { } tile || IndexOf(board, id) >= 0) return board;
            return board.Append(new BoardTile(id, tile.Size)).ToList();
        }

        /// <summary>Back to <see cref="Default"/>.</summary>
        public static IReadOnlyList<BoardTile> Reset() => Default;

        private static int IndexOf(IReadOnlyList<BoardTile> tiles, string id)
        {
            for (int i = 0; i < tiles.Count; i++) if (tiles[i].Id == id) return i;
            return -1;
        }

        /// <summary>
        /// <paramref name="board"/> with the places its <paramref name="shown"/> tiles hold filled by
        /// <paramref name="order"/>, in turn: the tiles hidden here stay exactly where they are.
        /// </summary>
        private static IReadOnlyList<BoardTile> Reordered(IReadOnlyList<BoardTile> board, IReadOnlyList<BoardTile> shown, IReadOnlyList<BoardTile> order)
        {
            var result = board.ToList();
            int k = 0;
            for (int i = 0; i < result.Count && k < order.Count; i++)
                if (IndexOf(shown, result[i].Id) >= 0) result[i] = order[k++];
            return result;
        }
    }
}
