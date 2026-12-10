using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class CommandCenterBoardTests
    {
        private static readonly GameMenuDevice Ally = new(Power: true, LivingRoom: false, Brightness: true, Rsr: true, Fsr4: true, FrameGen: true,
            FrameLimit: true, GameProfile: true, DesktopControls: true, CpuBoost: true, FanMode: true);

        private static BoardTile N(string id) => new(id, TileSize.Normal);
        private static BoardTile W(string id) => new(id, TileSize.Wide);
        private static string[] Ids(IEnumerable<BoardTile> tiles) => tiles.Select(t => t.Id).ToArray();

        private static GameMenuViewModel Model() =>
            new(() => Array.Empty<SuspendedGame>(), () => null, () => true, (_, _) => { });

        [Fact]
        public void TheDefaultBoardHasEachSettingOnceWithPowerWide()
        {
            var board = CommandCenterBoard.Default;
            Assert.Equal(new[] { "power", "bright", "vol", "ov", "fps", "hz", "rsr", "fsr4", "afmf", "profile", "desk" }, Ids(board));
            Assert.Equal(board.Count, board.Select(t => t.Id).Distinct().Count());
            Assert.True(board[0].Wide);
            Assert.All(board.Skip(1), t => Assert.Equal(TileSize.Normal, t.Size));
            // Every tile on it is one the catalogue has, and none of the tiles only added later.
            Assert.All(board, t => Assert.NotNull(CommandCenterBoard.Find(t.Id)));
            Assert.DoesNotContain("res", Ids(board));
        }

        [Fact]
        public void TheCatalogueSaysWhichTilesAreSliders()
        {
            var sliders = GameMenuEntries.Tiles.Where(e => e.Value.Slider).Select(e => e.Id);
            Assert.Equal(new[] { "bright", "vol", "sharp" }, sliders);
            Assert.Equal(TileSize.Wide, CommandCenterBoard.Find("power")!.Size);
            Assert.Null(CommandCenterBoard.Find("gone"));
            // The new tiles come after the old ones, a hundred apart, and never show on the full menu's Game tab.
            Assert.Equal(new[] { 1100, 1200, 1300, 1400, 1500, 1600, 1700 }, GameMenuEntries.Tiles.Skip(11).Select(e => e.Order));
            Assert.Equal(new[] { "power", "bright", "vol", "ov", "rsr", "fsr4", "afmf" }, GameMenuViewModel.TilesFor(Ally, GameMenuViewModel.OverGameContext));
        }

        [Fact]
        public void NothingSavedIsTheDefaultAndTheDefaultIsNotSaved()
        {
            Assert.Same(CommandCenterBoard.Default, CommandCenterBoard.Load(null));
            Assert.Null(CommandCenterBoard.ToSaved(CommandCenterBoard.Default));
            Assert.Null(CommandCenterBoard.ToSaved(CommandCenterBoard.Default.ToList()));
            var mine = new[] { N("vol"), W("power") };
            Assert.Same(mine, CommandCenterBoard.ToSaved(mine));
        }

        [Fact]
        public void ASavedBoardDropsUnknownAndRepeatedTilesAndGetsNoNewOnes()
        {
            var board = CommandCenterBoard.Load(new[] { W("vol"), N("gone"), N("power"), N("vol"), N(""), N("res") });
            Assert.Equal(new[] { W("vol"), N("power"), N("res") }, board);
            // Emptied by the player, it stays empty.
            Assert.Empty(CommandCenterBoard.Load(Array.Empty<BoardTile>()));
        }

        [Fact]
        public void TilesHiddenWhereTheCardIsKeepTheirPlace()
        {
            var board = new[] { N("profile"), N("vol"), N("desk"), N("ov") };
            // Over Home nothing is in front: Game profile and Desktop controls hide.
            var home = CommandCenterBoard.Shown(board, Ally, GameMenuViewModel.OverHomeContext);
            Assert.Equal(new[] { "vol", "ov" }, Ids(home));
            Assert.Equal(new[] { "profile", "vol", "desk", "ov" }, Ids(CommandCenterBoard.Shown(board, Ally, GameMenuViewModel.QuickContext)));
            // Moving Overlay before Volume over Home leaves the hidden tiles where they were.
            var moved = CommandCenterBoard.MoveBy(board, home, "ov", -1);
            Assert.Equal(new[] { "profile", "ov", "desk", "vol" }, Ids(moved));
            // A tile the device lacks hides everywhere, but stays on the board.
            var noPower = Ally with { Power = false };
            Assert.Equal(new[] { "vol" }, Ids(CommandCenterBoard.Shown(new[] { W("power"), N("vol") }, noPower, GameMenuViewModel.QuickContext)));
        }

        [Fact]
        public void TilesFlowIntoRowsTwoAcross()
        {
            var cells = CommandCenterBoard.Layout(new[] { W("power"), N("bright"), N("vol"), N("ov"), W("sharp"), N("fps") });
            Assert.Equal(new[] { (0, 0, 2), (1, 0, 1), (1, 1, 1), (2, 0, 1), (3, 0, 2), (4, 0, 1) }, cells.Select(c => (c.Row, c.Column, c.Span)));
            Assert.Equal(5, CommandCenterBoard.Rows(cells));
            Assert.Equal(0, CommandCenterBoard.Rows(CommandCenterBoard.Layout(Array.Empty<BoardTile>())));
            // The default board: Power on its own row, then two by two.
            var standard = CommandCenterBoard.Layout(CommandCenterBoard.Default);
            Assert.Equal(6, CommandCenterBoard.Rows(standard));
            Assert.Equal((5, 1), (standard[^1].Row, standard[^1].Column));
        }

        [Fact]
        public void LeftAndRightSwapWithTheNeighbour()
        {
            var board = new[] { W("power"), N("bright"), N("vol") };
            Assert.Equal(new[] { "bright", "power", "vol" }, Ids(CommandCenterBoard.MoveBy(board, board, "power", +1)));
            Assert.Equal(new[] { "power", "vol", "bright" }, Ids(CommandCenterBoard.MoveBy(board, board, "vol", -1)));
            // At an end, or not shown: the same board.
            Assert.Same(board, CommandCenterBoard.MoveBy(board, board, "power", -1));
            Assert.Same(board, CommandCenterBoard.MoveBy(board, board, "vol", +1));
            Assert.Same(board, CommandCenterBoard.MoveBy(board, board, "ov", +1));
            // The size goes with the tile.
            Assert.True(CommandCenterBoard.MoveBy(board, board, "power", +1)[1].Wide);
        }

        [Fact]
        public void UpAndDownMoveByRow()
        {
            var grid = new[] { N("a"), N("b"), N("c"), N("d") }.Select(t => t with { Id = Real(t.Id) }).ToArray();
            // bright vol / ov fps: down from bright lands under ov's row, in bright's column.
            Assert.Equal(new[] { "vol", "ov", "bright", "fps" }, Ids(CommandCenterBoard.MoveByRow(grid, grid, "bright", +1)));
            Assert.Equal(new[] { "bright", "fps", "vol", "ov" }, Ids(CommandCenterBoard.MoveByRow(grid, grid, "fps", -1)));
            // No row that way: the same board.
            Assert.Same(grid, CommandCenterBoard.MoveByRow(grid, grid, "bright", -1));
            Assert.Same(grid, CommandCenterBoard.MoveByRow(grid, grid, "fps", +1));

            // A Wide tile goes to the end of the row below, or the start of the row above.
            var mixed = new[] { W("power"), N("bright"), N("vol"), N("ov") };
            Assert.Equal(new[] { "bright", "vol", "power", "ov" }, Ids(CommandCenterBoard.MoveByRow(mixed, mixed, "power", +1)));
            var low = new[] { N("bright"), N("vol"), W("power") };
            Assert.Equal(new[] { "power", "bright", "vol" }, Ids(CommandCenterBoard.MoveByRow(low, low, "power", -1)));
            // A Normal tile over a Wide one goes past it.
            var over = new[] { N("bright"), N("vol"), W("power"), N("ov") };
            Assert.Equal(new[] { "vol", "power", "bright", "ov" }, Ids(CommandCenterBoard.MoveByRow(over, over, "bright", +1)));
            // Up beside a lone tile (vol, alone before power): into that row, before power.
            var lone = new[] { N("vol"), W("power"), N("ov"), N("fps") };
            Assert.Equal(new[] { "vol", "fps", "power", "ov" }, Ids(CommandCenterBoard.MoveByRow(lone, lone, "fps", -1)));
            // Down over an empty cell (the last row has only ov): beside the nearest tile there.
            var last = new[] { N("bright"), N("vol"), N("ov") };
            Assert.Equal(new[] { "bright", "ov", "vol" }, Ids(CommandCenterBoard.MoveByRow(last, last, "vol", +1)));
        }

        private static string Real(string letter) => letter switch { "a" => "bright", "b" => "vol", "c" => "ov", _ => "fps" };

        [Fact]
        public void ResizeRemoveAddAndReset()
        {
            var board = new[] { W("power"), N("vol") };
            Assert.Equal(new[] { N("power"), N("vol") }, CommandCenterBoard.ToggleSize(board, "power"));
            Assert.Equal(new[] { W("power"), W("vol") }, CommandCenterBoard.ToggleSize(board, "vol"));
            Assert.Equal(new[] { N("vol") }, CommandCenterBoard.Remove(board, "power"));
            Assert.Equal(new[] { W("power"), N("vol"), N("res") }, CommandCenterBoard.Add(board, "res"));
            // Added at its catalogue size; never twice; never one the catalogue lacks.
            Assert.Equal(W("power"), CommandCenterBoard.Add(new[] { N("vol") }, "power")[^1]);
            Assert.Same(board, CommandCenterBoard.Add(board, "vol"));
            Assert.Same(board, CommandCenterBoard.Add(board, "gone"));
            Assert.Same(CommandCenterBoard.Default, CommandCenterBoard.Reset());
        }

        [Fact]
        public void TheAddListHasWhatTheDeviceHasAndIsNotOnTheBoard()
        {
            Assert.Equal(new[] { "res", "sharp", "draw", "boost", "fan", "charge", "ovpos" }, CommandCenterBoard.Addable(CommandCenterBoard.Default, Ally));
            // Game profile and Desktop controls can be added wherever the board is edited (over Home too), when the device has them.
            var board = new[] { N("vol") };
            var overHome = Ally with { GameProfile = false, DesktopControls = false };
            Assert.Contains("profile", CommandCenterBoard.Addable(board, overHome));
            Assert.Contains("desk", CommandCenterBoard.Addable(board, overHome));
            // A living-room PC without Scarlett's power control: none of the driver's, power or device tiles.
            var tv = new GameMenuDevice(Power: false, LivingRoom: true, Brightness: true, Rsr: true, Fsr4: true, FrameGen: true);
            Assert.Equal(new[] { "ov", "desk", "hz", "res", "ovpos" }, CommandCenterBoard.Addable(board, tv));
        }

        [Fact]
        public void TheModelEditsTheBoardOnlyWhileEditingOnCommandCenter()
        {
            var model = Model();
            model.OpenQuick("steam:a", fullMenu: false);
            Assert.False(model.StartEditing()); // the Game tab
            model.Run(GameMenuViewModel.SelectTab, MenuTab.Performance);
            Assert.False(model.EditBoard(b => CommandCenterBoard.Remove(b, "vol")));
            Assert.True(model.StartEditing());
            Assert.True(model.Editing);
            Assert.True(model.Carry("vol"));
            Assert.False(model.Carry("res")); // not on the board
            Assert.Equal("vol", model.Carried);
            Assert.True(model.EditBoard(b => CommandCenterBoard.Remove(b, "vol")));
            Assert.Null(model.Carried); // let go: it is gone
            Assert.False(model.EditBoard(b => b)); // nothing changed
            Assert.Equal(CommandCenterBoard.Remove(CommandCenterBoard.Default, "vol"), model.Board);
            Assert.Equal(model.Board, model.TakeBoardChange());
            Assert.Null(model.TakeBoardChange());
            // Another tab ends the edit.
            model.Run(GameMenuViewModel.NextTab);
            Assert.False(model.Editing);
            // The full menu has no board to edit.
            model.OpenOverGame("steam:a");
            model.Run(GameMenuViewModel.SelectTab, MenuTab.Performance);
            Assert.False(model.StartEditing());
        }

        [Fact]
        public void TheTriggersStepPowerOnlyWithThePowerTileAndNotWhileEditing()
        {
            var model = Model();
            model.OpenOverHome(MenuTab.Performance);
            Assert.True(model.TriggersStepPower);
            model.StartEditing();
            Assert.False(model.TriggersStepPower);
            Assert.False(model.Run(GameMenuViewModel.PowerUp));
            model.EditBoard(b => CommandCenterBoard.Remove(b, "power"));
            model.StopEditing();
            Assert.False(model.TriggersStepPower);
            model.LoadBoard(CommandCenterBoard.Default);
            Assert.True(model.TriggersStepPower);
            Assert.Null(model.TakeBoardChange()); // loaded, not edited
            model.Closed();
            Assert.False(model.Editing);
        }

        [Fact]
        public void TheCardsTilesAreTheBoardsThatShow()
        {
            var model = Model();
            model.LoadBoard(new[] { N("desk"), W("vol"), N("res") });
            var shown = model.PickBoard(Ally, GameMenuViewModel.OverHomeContext);
            Assert.Equal(new[] { W("vol"), N("res") }, shown);
            Assert.Equal(new[] { "vol", "res" }, model.Tiles);
            Assert.Equal(new[] { "desk", "vol", "res" }, Ids(model.PickBoard(Ally, GameMenuViewModel.QuickContext)));
        }
    }
}
