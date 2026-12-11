using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using static Scarlett.Surfaces.GameMenuState;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The card's Command Center tab (Quick access beside a game or app, over Home and on the desktop): a board of quick
    /// tiles two across, each setting once, Normal (one column) or Wide (both), in the player's order
    /// (<see cref="CommandCenterBoard"/>, the model's <see cref="GameMenuViewModel.Board"/>), and under it the Edit row.
    /// Editing, A picks a tile up and the D-pad moves it, Y makes it Wide or Normal, X removes it, an Add tile at the end
    /// adds one, Reset to default asks first, and B is done; the board is saved in the settings when the edit ends. The
    /// quick tiles' parts (one per ID, at either size) are here too: the full menu's Game tab draws the same tiles
    /// (BuildQuickTileGrid), Normal, as it always has.
    /// </summary>
    internal sealed partial class GameMenuSurface
    {
        // The card's foot: its usual hints, and those while the board is edited (SidebarHints, ShowCardHints).
        private FrameworkElement? _cardHintsNormal, _cardHintsEdit;
        // Where both lines of hints sit, one over the other (SidebarHints); the edit line goes in when it is first needed.
        private Grid? _cardHintsHost;
        // The board's tiles as last drawn (what shows where the card is), and what each item on the tab is: a tile's ID,
        // the Add tile (CommandCenterBoard.AddSlot), or the Edit / Done and Reset rows.
        private IReadOnlyList<BoardTile> _boardShown = Array.Empty<BoardTile>();
        private readonly Dictionary<MenuItem, string> _boardKeys = new();
        private const string EditRowKey = "#edit", ResetRowKey = "#reset";

        // ── The board, saved ────────────────────────────────────────────

        /// <summary>The board as the settings have it (none saved: the default; unknown tiles left out).</summary>
        private static IReadOnlyList<BoardTile> SavedCommandCenterBoard() =>
            CommandCenterBoard.Load(SettingsStore.Data.CommandCenterTiles?.Select(t => new BoardTile(t.Id ?? "", t.Wide ? TileSize.Wide : TileSize.Normal)));

        /// <summary>Save the board if it has been edited since it was loaded or last saved: the default is saved as nothing.</summary>
        private void SaveCommandCenterBoard()
        {
            if (_model.TakeBoardChange() is not { } board) return;
            SettingsStore.Data.CommandCenterTiles = CommandCenterBoard.ToSaved(board)?.Select(t => new CommandCenterTile { Id = t.Id, Wide = t.Wide }).ToList();
            SettingsStore.Save();
            DebugLogger.Log($"[GameMenu] Command Center board saved: {string.Join(", ", board.Select(t => t.Wide ? t.Id + " (wide)" : t.Id))}");
        }

        // ── The tab ─────────────────────────────────────────────────────

        /// <summary>
        /// The card's Command Center tab: its heading, the board, and the Edit row (Done and Reset to default while editing).
        /// The Full menu row, where it is offered, comes after (FillMenuRows).
        /// </summary>
        private void BuildQuickPerformanceTab()
        {
            _boardKeys.Clear();
            string heading = TabName(MenuTab.Performance) + (_model.Editing ? " · " + L10n.Get("Editing") : "");
            var column = new StackPanel
            {
                Spacing = QuickTileGap, Width = MenuListWidth, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 24),
                Children = { QuickTabHeading(heading), BuildCommandCenterBoard() },
            };
            AddBoardEditRows(column);
            _menuList = column; // follows the sidebar's width (FitMenuList)
            _menuBody!.Children.Add(new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        }

        /// <summary>
        /// The board part: the model's board as it shows where the card is, laid two across (CommandCenterBoard.Layout),
        /// each tile drawn by its ID at its size; each row as tall as its tallest tile. While editing, the Add tile last.
        /// </summary>
        private Grid BuildCommandCenterBoard()
        {
            var device = MenuTileDevice(_menuState);
            var shown = _model.PickBoard(device, _model.Context);
            _menuTileIds = shown.Select(t => t.Id).ToList();
            _menuTileDevice = device;
            _menuTileContext = _model.Context;
            _boardShown = shown;

            bool editing = _model.Editing;
            bool adds = editing && CommandCenterBoard.Addable(_model.Board, device).Count > 0;
            var cells = CommandCenterBoard.Layout(adds ? shown.Append(new BoardTile(CommandCenterBoard.AddSlot, TileSize.Normal)).ToList() : shown);
            var grid = new Grid { RowSpacing = QuickTileGap, ColumnSpacing = QuickTileGap, VerticalAlignment = VerticalAlignment.Top };
            for (int c = 0; c < CommandCenterBoard.Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int r = 0; r < CommandCenterBoard.Rows(cells); r++)
            {
                double height = cells.Where(x => x.Row == r).Max(x => BoardTileHeight(x.Tile));
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
            }
            foreach (var cell in cells)
            {
                void Place(FrameworkElement el, int _)
                {
                    Grid.SetRow(el, cell.Row);
                    Grid.SetColumn(el, cell.Column);
                    Grid.SetColumnSpan(el, cell.Span);
                    grid.Children.Add(el);
                }
                if (cell.Tile.Id == CommandCenterBoard.AddSlot)
                {
                    _boardKeys[AddBoardAddTile(Place)] = CommandCenterBoard.AddSlot;
                    continue;
                }
                if (AddBoardTile(cell.Tile, Place) is not { } item) continue;
                _boardKeys[item] = cell.Tile.Id;
                if (editing) MakeEditable(item, cell.Tile.Id);
            }
            return grid;
        }

        /// <summary>A tile's height on the board: the Wide Power tile has its watts under the mode; the rest a tile row's.</summary>
        private static double BoardTileHeight(BoardTile tile) =>
            tile.Id == GameMenuViewModel.PowerTile && tile.Wide ? Metrics.GameMenu.QuickPowerTileHeight : QuickTileHeight;

        /// <summary>One of the board's tiles, by its ID, at its size (null: an ID nothing draws).</summary>
        private MenuItem? AddBoardTile(BoardTile tile, Action<FrameworkElement, int> place)
        {
            if (tile.Id == GameMenuViewModel.PowerTile) return tile.Wide ? PowerSliderTile(place) : PowerTile(place, span: 1);
            return QuickTileSpecFor(tile.Id) is { } spec ? AddQuickTile(spec, tile.Wide, place) : null;
        }

        /// <summary>
        /// While editing, a tile doesn't change its setting: A (or a tap) picks it up or drops it, and its edge is a little
        /// brighter so the board reads as being arranged. The one picked up has the held look (green ring, ‹ ›).
        /// </summary>
        private void MakeEditable(MenuItem item, string id)
        {
            if (_tourMenuShowing) return;
            item.Activate = () => PickUpBoardTile(id);
            item.Adjust = null;
            item.Grab = false;
            item.Commit = null;
            item.Idle = Paint(Palette.LightAt(Theming.Opacity.Stronger));
            if (_model.Carried == id) item.Grabbed?.Invoke(true);
        }

        /// <summary>The tile picked up while editing: drawn held, its ring green.</summary>
        private bool IsCarried(MenuItem item) =>
            _model.Carried is { } carried && _boardKeys.TryGetValue(item, out var key) && key == carried;

        // ── The tiles' parts ────────────────────────────────────────────

        /// <summary>
        /// What a quick tile shows and does, by its ID: its icon and name, its value (and a sample for the tour), a fraction
        /// for a value with a range, when it is dimmed, and either what Left / Right do while A holds it (a slider) or what A
        /// does. Each does what its settings row does.
        /// </summary>
        private sealed record QuickTileSpec(string Glyph, string Label, Func<JsonObject, string> Value, (string Value, double? Fraction) Sample,
            Func<JsonObject, double?>? Fraction = null, Func<JsonObject, bool>? Enabled = null, Action<int>? Grab = null, Action? Toggle = null);

        /// <summary>The tile <paramref name="id"/>'s spec (the Power tile has its own parts: PowerTile, PowerSliderTile).</summary>
        private QuickTileSpec? QuickTileSpecFor(string id)
        {
            static string OnOff(bool on) => L10n.Get(on ? "On" : "Off");
            return id switch
            {
                GameMenuViewModel.BrightnessTile => new("", L10n.Get("Brightness"), st => MenuBrightness(st) is double b ? $"{b:0}%" : "—", ("60%", 0.6),
                    Fraction: st => MenuBrightness(st) / 100, Enabled: st => MenuBrightness(st) != null, Grab: MenuStepBrightness),
                GameMenuViewModel.VolumeTile => new("", L10n.Get("Volume"), st => MenuVolume(st) is double v ? $"{v:0}" : "—", ("50", 0.5),
                    Fraction: st => MenuVolume(st) / 100, Enabled: st => MenuVolume(st) != null, Grab: MenuStepVolume),
                GameMenuViewModel.OverlayTile => new("", L10n.Get("Overlay"), MenuOverlayStyleName, (L10n.Get("Off"), null), Toggle: MenuCycleOverlayStyle),
                GameMenuViewModel.RsrTile => new("", "RSR", _ => OnOff(AmdGraphics.Read().Rsr.On), (OnOff(false), null), Toggle: MenuToggleRsr),
                GameMenuViewModel.Fsr4Tile => new("", "FSR 4.1", _ => OnOff(AmdGraphics.Read().Fsr4.On), (OnOff(false), null), Toggle: MenuToggleFsr4),
                GameMenuViewModel.FrameGenTile => new("", "AFMF", _ => OnOff(AmdGraphics.Read().FrameGen.On), (OnOff(false), null), Toggle: MenuToggleFrameGen),
                GameMenuViewModel.FrameLimitTile => new("", L10n.Get("FrameRateLimit"), st => MenuFrameLimitLabel(MenuFrameLimit(st)), ("60 FPS", null), Toggle: MenuPickFrameLimit),
                GameMenuViewModel.GameProfileTile => new("", L10n.Get("GameProfile"), st => OnOff(MenuProfileOn(st)), (OnOff(true), null), Toggle: MenuToggleGameProfile),
                GameMenuViewModel.DesktopControlsTile => new("", L10n.Get("DesktopControls"), st => OnOff(Bool(Obj(st, "desk"), "on") == true), (OnOff(false), null), Toggle: MenuToggleDesktopControls),
                GameMenuViewModel.RefreshRateTile => new("", L10n.Get("RefreshRate"), st => Num(Obj(st, "disp"), "hz") is double hz ? $"{hz:0} Hz" : "—", ("120 Hz", null), Toggle: MenuPickRefreshRate),
                GameMenuViewModel.ResolutionTile => new("", L10n.Get("Resolution"), MenuResolutionLabel, ("1920 × 1080", null), Toggle: MenuPickResolution),
                GameMenuViewModel.RsrSharpnessTile => new("", L10n.Get("RSRSharpness"), _ => MenuRsrSharpnessLabel(), ("80%", 0.8),
                    Fraction: _ => MenuRsrSharpness() ?? 0, Enabled: _ => AmdGraphics.Read().Rsr.On, Grab: MenuStepRsrSharpness),
                GameMenuViewModel.PowerDrawTile => new("", L10n.Get("PowerDrawNow"), st => Num(Obj(st, "m"), "draw") is double draw ? $"{draw:0.0} W" : "—", ("14.2 W", null)),
                GameMenuViewModel.CpuBoostTile => new("", L10n.Get("CpuBoost"), st => Bool(Obj(st, "sys"), "boost") is bool b ? OnOff(b) : "—", (OnOff(true), null),
                    Enabled: st => Bool(Obj(st, "sys"), "boost") != null, Toggle: MenuToggleCpuBoost),
                GameMenuViewModel.FanModeTile => new("", L10n.Get("FanMode"), st => L10n.Get(FanProfiles.KeyFor(Str(Obj(st, "sys"), "fanMode"))), (L10n.Get("Automatic"), null),
                    Toggle: MenuCycleFanMode),
                GameMenuViewModel.ChargeLimitTile => new("", L10n.Get("ChargeLimit"), MenuChargeLimitLabel, ("80%", null), Toggle: MenuCycleChargeLimit),
                GameMenuViewModel.OverlayPositionTile => new("", L10n.Get("OverlayPosition"), MenuOverlayPositionName, (L10n.Get("TopRight"), null),
                    Enabled: MenuOverlayShowing, Toggle: MenuPickOverlayPosition),
                _ => null,
            };
        }

        /// <summary>
        /// A quick tile from its spec, put in place by <paramref name="place"/>: Normal, its name over its value (a thin
        /// bar under a value with a range); Wide, the same across both columns, or for a value with a range a slider (its
        /// name and value over a track with a thumb). A holds a slider (Left / Right change it, knocking against the ends;
        /// A or B let go); A runs the others.
        /// </summary>
        private MenuItem AddQuickTile(QuickTileSpec spec, bool wide, Action<FrameworkElement, int> place)
        {
            bool slider = wide && spec.Fraction != null && spec.Grab != null;
            var view = slider ? NewWideSliderTile(spec.Label, spec.Glyph) : NewMenuTile(spec.Label, spec.Glyph, bar: spec.Fraction != null);
            view.Holdable = spec.Grab != null;
            place(view.El, wide ? CommandCenterBoard.Columns : 1);
            // Knock against the end when the value can't go further, as the settings sliders do.
            Action<int>? step = spec.Grab == null ? null : dir =>
            {
                var before = _menuState is { } s0 ? spec.Value(s0) : null;
                spec.Grab(dir);
                ApplyMenuState();
                if (_menuState is { } s1 && before == spec.Value(s1)) SliderMotion.Bump((UIElement?)view.Track ?? view.Value, dir);
            };
            var item = AddItem(view.El, 1, 0, spec.Toggle, step, st =>
            {
                view.Value.Text = spec.Value(st);
                view.El.Opacity = spec.Enabled?.Invoke(st) ?? true ? 1 : 0.45;
                if (spec.Fraction != null) view.SetFraction(spec.Fraction(st));
            });
            item.Tile = true;
            item.Grab = spec.Grab != null;
            item.Grabbed = view.Held;
            item.Idle = Paint(MenuTileEdge);
            if (_tourMenuShowing)
            {
                view.Value.Text = spec.Sample.Value;
                view.SetFraction(spec.Sample.Fraction);
            }
            return item;
        }

        /// <summary>
        /// A Wide slider tile: its icon and name on the left of the top line and its value on the right (‹ › beside it while
        /// held), and under them a track whose fill and thumb show the value.
        /// </summary>
        private MenuTileView NewWideSliderTile(string label, string glyph)
        {
            var view = new MenuTileView { Sub = new TextBlock() };
            var head = new Grid { ColumnSpacing = 8 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new FontIcon { Glyph = glyph, FontSize = TypeRamp.BodyLarge, Foreground = Paint(MenuMuted), VerticalAlignment = VerticalAlignment.Center });
            var name = new TextBlock
            {
                Text = label, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, Foreground = Paint(Palette.TextSecondary),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(name, 1);
            head.Children.Add(name);
            view.Value = new TextBlock { FontSize = TypeRamp.TitleSmall, FontWeight = TypeRamp.Bold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            view.Less = TileChevron("‹");
            view.More = TileChevron("›");
            var valueRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { view.Less, view.Value, view.More } };
            Grid.SetColumn(valueRow, 2);
            head.Children.Add(valueRow);

            var track = NewSliderTrack(view);
            var content = new Grid { RowSpacing = 4 };
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(head);
            Grid.SetRow(track, 2);
            content.Children.Add(track);
            view.El = new Border { CornerRadius = Shape.CornerXL, Padding = QuickTilePadding, Background = TileFill, Child = content };
            view.El.SizeChanged += (_, _) => view.Fit();
            return view;
        }

        /// <summary>
        /// A slider's track part for a tile: a bar with a fill that grows on the compositor and a thumb that slides along it
        /// (<see cref="MenuTileView.SetFraction"/> moves both).
        /// </summary>
        private static Grid NewSliderTrack(MenuTileView view)
        {
            double knob = Metrics.GameMenu.QuickSliderKnobSize, bar = Metrics.GameMenu.QuickSliderBarHeight;
            view.Fill = new Border
            {
                Height = bar, CornerRadius = Shape.PillCorner(bar), Background = Paint(Palette.OverlayLight), VerticalAlignment = VerticalAlignment.Center,
                Scale = new System.Numerics.Vector3(0, 1, 1), ScaleTransition = new Vector3Transition { Duration = Motion.Fast },
            };
            view.Knob = new Border
            {
                Width = knob, Height = knob, CornerRadius = Shape.PillCorner(knob), Background = Paint(Palette.OverlayLight),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                TranslationTransition = new Vector3Transition { Duration = Motion.Fast },
            };
            var track = new Grid
            {
                Height = knob,
                Children =
                {
                    new Border { Height = bar, CornerRadius = Shape.PillCorner(bar), Background = Paint(Palette.LightAt(Theming.Opacity.Strong)), VerticalAlignment = VerticalAlignment.Center },
                    view.Fill, view.Knob,
                },
            };
            view.Track = track;
            track.SizeChanged += (_, _) => view.PlaceKnob();
            return track;
        }

        /// <summary>
        /// The Power tile Wide, as the Command Center widget had it: "Power" between LT and RT, the mode large with its
        /// marks (LT / RT step it, as anywhere on the tab), and under them the power limit's watts (‹ › while held) over a
        /// slider. A holds the tile: Left / Right then change the watts 1 W at a time, which switches the mode to Manual
        /// (MenuStepManualWatts, as the Manual power limit row does), knocking against 7 and 35 W. While another app
        /// controls performance it names that app and has no slider.
        /// </summary>
        private MenuItem PowerSliderTile(Action<FrameworkElement, int> place)
        {
            var view = new MenuTileView { Sub = new TextBlock(), Holdable = true };
            var mode = new TextBlock
            {
                FontSize = TypeRamp.TitleSmall, FontWeight = TypeRamp.Bold, TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var marks = PowerModeMarks(out var light);
            view.Value = new TextBlock { FontSize = TypeRamp.BodyLarge, FontWeight = TypeRamp.Bold, VerticalAlignment = VerticalAlignment.Center };
            view.Less = TileChevron("‹");
            view.More = TileChevron("›");
            var watts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = { view.Less, view.Value, view.More } };
            var track = NewSliderTrack(view);
            var limit = new StackPanel { Spacing = 2, Children = { watts, track } };

            var content = new Grid { RowSpacing = 4 };
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(PowerTileHead());
            Grid.SetRow(mode, 1);
            content.Children.Add(mode);
            Grid.SetRow(marks, 2);
            content.Children.Add(marks);
            Grid.SetRow(limit, 4);
            content.Children.Add(limit);
            view.El = new Border { CornerRadius = Shape.CornerXL, Padding = QuickTilePadding, Background = TileFill, Child = content };
            view.El.SizeChanged += (_, _) => view.Fit();
            place(view.El, CommandCenterBoard.Columns);

            Action<int> step = dir =>
            {
                var before = _menuState is { } s0 ? (MenuWatts(s0), MenuMode(s0)) : default;
                MenuStepManualWatts(dir);
                if (_menuState is { } s1 && (MenuWatts(s1), MenuMode(s1)) == before) SliderMotion.Bump(track, dir);
            };
            var item = AddItem(view.El, 1, 0, null, step, st =>
            {
                bool ours = Bool(st, "scarlett") != false;
                string now = MenuMode(st);
                int w = MenuWatts(st);
                mode.Text = ours ? L10n.Get(MenuModes.First(x => x.Id == now).Key) : PowerService.OemSoftware;
                light(ours ? now : null);
                limit.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
                view.Value.Text = w > 0 ? $"{w} W" : "—";
                view.SetFraction(w > 0 ? MenuManualShare(w) : 0);
            });
            item.Tile = true;
            item.Grab = true;
            item.Grabbed = view.Held;
            item.Idle = Paint(MenuTileEdge);
            if (_tourMenuShowing)
            {
                mode.Text = L10n.Get("Performance");
                light("perf");
                view.Value.Text = "17 W";
                view.SetFraction(MenuManualShare(17));
            }
            return item;
        }

        /// <summary>The Add tile at the board's end while editing: A (or a tap) opens the list of tiles to add.</summary>
        private MenuItem AddBoardAddTile(Action<FrameworkElement, int> place)
        {
            var el = new Border
            {
                CornerRadius = Shape.CornerXL, Padding = QuickTilePadding, Background = Paint(Palette.LightAt(Theming.Opacity.Subtle)),
                Child = new StackPanel
                {
                    Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new FontIcon { Glyph = "", FontSize = TypeRamp.TitleSmall, Foreground = Paint(Palette.TextSecondary) },
                        new TextBlock { Text = L10n.Get("Add"), FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, Foreground = Paint(Palette.TextSecondary) },
                    },
                },
            };
            place(el, 1);
            var item = AddItem(el, 1, 0, OpenBoardAddList);
            item.Tile = true;
            item.Idle = Paint(Palette.LightAt(Theming.Opacity.Stronger));
            item.Title = L10n.Get("Add");
            return item;
        }

        /// <summary>A tile's name, as the Add list and the log say it.</summary>
        private string BoardTileName(string id) => id == GameMenuViewModel.PowerTile ? L10n.Get("Power") : QuickTileSpecFor(id)?.Label ?? id;

        /// <summary>
        /// A row of the card's (the Edit, Done and Reset to default rows, and Full menu): an icon or glyph, then its name,
        /// on a faint fill.
        /// </summary>
        private static Border QuickActionRow(FrameworkElement lead, string label)
        {
            var g = new Grid { ColumnSpacing = 10 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(lead);
            var text = new TextBlock
            {
                Text = label, FontSize = TypeRamp.BodyLarge, FontWeight = TypeRamp.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            return new Border
            {
                CornerRadius = Shape.CornerLarge, Padding = new Thickness(14, 10, 14, 10),
                Background = Paint(Palette.LightAt(Theming.Opacity.Subtle)), Child = g,
            };
        }

        /// <summary>
        /// The Edit row under the board; while editing, Done in its place and Reset to default after it. Not in the tour's
        /// preview: the tour never edits.
        /// </summary>
        private void AddBoardEditRows(StackPanel column)
        {
            if (_tourMenuShowing) return;
            void Row(string glyph, string label, Action activate, string key)
            {
                var icon = new FontIcon { Glyph = glyph, FontSize = TypeRamp.Body, Foreground = Paint(Palette.TextSecondary), VerticalAlignment = VerticalAlignment.Center };
                var row = QuickActionRow(icon, label);
                column.Children.Add(row);
                var item = AddItem(row, 2, 0, activate);
                item.Title = label;
                _boardKeys[item] = key;
            }
            if (!_model.Editing)
            {
                Row("", L10n.Get("CommandCenterEdit"), StartBoardEdit, EditRowKey);
                return;
            }
            Row("", L10n.Get("Done"), FinishBoardEdit, EditRowKey);
            Row("", L10n.Get("ResetToDefault"), AskResetBoard, ResetRowKey);
        }

        // ── Editing ─────────────────────────────────────────────────────

        /// <summary>The Edit row: the board is edited, the cursor on its first tile (or Done when there is none).</summary>
        private void StartBoardEdit()
        {
            if (_tourMenuShowing || !_model.StartEditing()) return;
            SetMenuGrab(null);
            DebugLogger.Log("[GameMenu] editing the Command Center board");
            RedrawBoard(_boardShown.Count > 0 ? _boardShown[0].Id : EditRowKey, EditRowKey);
        }

        /// <summary>Done (B, or the Done row): a tile picked up is dropped where it is, and the board is saved (FillMenuRows).</summary>
        private void FinishBoardEdit()
        {
            if (!_model.Editing) return;
            _model.StopEditing();
            RedrawBoard(EditRowKey);
        }

        /// <summary>Reset to default, after the menu's question.</summary>
        private void AskResetBoard() =>
            AskInMenu(L10n.Get("CommandCenterResetQuestion"), L10n.Get("CommandCenterResetDescription"), L10n.Get("Reset"), () =>
            {
                if (_model.EditBoard(_ => CommandCenterBoard.Reset())) RedrawBoard(ResetRowKey);
            });

        /// <summary>
        /// The Add tile: the menu's list of every tile not on the board that this device has, those that show only beside a
        /// game or app included; the one picked goes at the board's end, the cursor on it (on the Add tile when it doesn't
        /// show here).
        /// </summary>
        private void OpenBoardAddList()
        {
            var device = _menuTileDevice ?? MenuTileDevice(_menuState);
            var ids = CommandCenterBoard.Addable(_model.Board, device);
            OpenPicker(L10n.Get("CommandCenterAddTile"), ids.Select(id => (BoardTileName(id), false, (Action)(() =>
            {
                if (_model.EditBoard(b => CommandCenterBoard.Add(b, id))) RedrawBoard(id, CommandCenterBoard.AddSlot, EditRowKey);
            }))).ToList());
        }

        /// <summary>A (or a tap) on a tile while editing: pick it up, or drop it if it is the one picked up.</summary>
        private void PickUpBoardTile(string id)
        {
            var before = _model.Carried;
            _model.Carry(before == id ? null : id);
            foreach (var (item, key) in _boardKeys)
                if (key == before || key == _model.Carried) item.Grabbed?.Invoke(key == _model.Carried);
            UpdateMenuFocus();
        }

        /// <summary>
        /// The buttons while the board is edited. With a tile picked up the D-pad moves it (Left / Right a place, Up / Down a
        /// row) and A drops it; otherwise the D-pad moves the cursor and A picks up the tile under it (or runs the Add tile,
        /// Done or Reset). Y makes the tile Wide or Normal, X removes it, B drops what is held and is done.
        /// </summary>
        private void BoardEditInput(PadButton b)
        {
            if (_menuItems.Count == 0) return;
            var cur = _menuItems[Math.Clamp(_model.Cursor, 0, _menuItems.Count - 1)];
            string? key = _boardKeys.TryGetValue(cur, out var k) ? k : null;
            string? target = _model.Carried ?? (key != null && CommandCenterBoard.Find(key) != null ? key : null);
            switch (b)
            {
                case PadButton.A:
                    if (_model.Carried != null) PickUpBoardTile(_model.Carried);
                    else ActivateMenuItem(cur);
                    UiSound.Play(ElementSoundKind.Invoke);
                    return;
                case PadButton.B:
                    FinishBoardEdit();
                    UiSound.Play(ElementSoundKind.GoBack);
                    return;
                case PadButton.Y when target is { } resized:
                    if (_model.EditBoard(x => CommandCenterBoard.ToggleSize(x, resized))) RedrawBoard(resized);
                    UiSound.Play(ElementSoundKind.Invoke);
                    return;
                case PadButton.X when target is { } removed:
                {
                    int i = _boardShown.ToList().FindIndex(t => t.Id == removed);
                    string next = i >= 0 && i + 1 < _boardShown.Count ? _boardShown[i + 1].Id : i > 0 ? _boardShown[i - 1].Id : CommandCenterBoard.AddSlot;
                    if (_model.EditBoard(x => CommandCenterBoard.Remove(x, removed))) RedrawBoard(next, CommandCenterBoard.AddSlot, EditRowKey);
                    UiSound.Play(ElementSoundKind.Hide);
                    return;
                }
                case PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down:
                {
                    int dx = b == PadButton.Left ? -1 : b == PadButton.Right ? 1 : 0, dy = b == PadButton.Up ? -1 : b == PadButton.Down ? 1 : 0;
                    if (_model.Carried is not { } carried)
                    {
                        MoveSpatial(dx, dy);
                        return;
                    }
                    var shown = _boardShown;
                    bool moved = _model.EditBoard(x => dx != 0 ? CommandCenterBoard.MoveBy(x, shown, carried, dx) : CommandCenterBoard.MoveByRow(x, shown, carried, dy));
                    if (moved)
                    {
                        RedrawBoard(carried);
                        UiSound.Play(ElementSoundKind.Focus);
                    }
                    else if (dx != 0) SliderMotion.Bump(cur.El, dx); // at an end of the board
                    return;
                }
            }
        }

        /// <summary>
        /// The tab built again after an edit (the model has the board and what is picked up), the cursor on the first of
        /// <paramref name="focus"/> that is on it (a tile's ID, the Add tile, the Edit / Done or Reset row) and in view.
        /// </summary>
        private void RedrawBoard(params string[] focus)
        {
            FillMenuRows();
            foreach (var want in focus)
            {
                int index = _menuItems.FindIndex(i => _boardKeys.TryGetValue(i, out var key) && key == want);
                if (index < 0) continue;
                _model.Run(GameMenuViewModel.Select, index);
                UpdateMenuFocus();
                var el = _menuItems[index].El;
                void Show(object sender, RoutedEventArgs e)
                {
                    el.Loaded -= Show;
                    el.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5 });
                }
                el.Loaded += Show;
                return;
            }
        }

        /// <summary>The card's foot: the edit hints in place of the usual ones while the board is edited (and the clock out of their way).</summary>
        private void ShowCardHints()
        {
            bool editing = _model.Editing && CardTilesShown;
            if (editing && _cardHintsEdit == null && _cardHintsHost != null)
            {
                _cardHintsEdit = CardHintsLine(BoardEditHints());
                _cardHintsHost.Children.Add(_cardHintsEdit);
            }
            if (_cardHintsNormal != null) _cardHintsNormal.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
            if (_cardHintsEdit != null) _cardHintsEdit.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            if (_menuSidebar != null && _menuStatus != null) _menuStatus.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The foot's hints while the board is edited.</summary>
        private static (string Key, string Label)[] BoardEditHints() => new[]
        {
            ("A", L10n.Get("Move")), ("Y", L10n.Get("Size")), ("X", L10n.Get("Remove")), ("B", L10n.Get("Done")),
        };

        // ── Commands the settings rows and the board's tiles share ──────

        /// <summary>The manual power limit's range (the Manual power limit row, the Wide Power tile's slider).</summary>
        private const int MenuManualMinWatts = 7, MenuManualMaxWatts = 35;

        /// <summary>Where <paramref name="watts"/> sit along the manual power limit's range, 0 to 1.</summary>
        private static double MenuManualShare(int watts) => Math.Clamp((watts - MenuManualMinWatts) / (double)(MenuManualMaxWatts - MenuManualMinWatts), 0, 1);

        /// <summary>
        /// The power limit a watt up or down (from 15 W when Windows decides), in Manual: changing it switches the mode to
        /// Manual (MenuSetWatts with manual on), for the game when it has a profile, else the default. Not while another
        /// app controls performance.
        /// </summary>
        private void MenuStepManualWatts(int dir)
        {
            var st = _menuState; if (st == null) return;
            if (Bool(st, "scarlett") == false)
            {
                ShowToast(PowerService.Oem(L10n.Get("ArmouryCrateControlSwitchScarlettPerformance2")), ms: 3500);
                return;
            }
            int w = MenuWatts(st);
            MenuSetWatts(Math.Clamp((w > 0 ? w : 15) + dir, MenuManualMinWatts, MenuManualMaxWatts), true);
        }

        /// <summary>The screen's resolution as the Screen card shows it ("1920 × 1080").</summary>
        private static string MenuResolutionLabel(JsonObject st) => Num(Obj(st, "disp"), "w") is double w ? $"{w:0} × {Num(Obj(st, "disp"), "h"):0}" : "—";

        /// <summary>The display's resolutions in a list over the menu (the Screen card's row, the Resolution tile).</summary>
        private void MenuPickResolution()
        {
            var st = _menuState; if (st == null) return;
            var modes = (Obj(st, "disp")?["modes"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList() ?? new();
            string cur = $"{Num(Obj(st, "disp"), "w"):0}x{Num(Obj(st, "disp"), "h"):0}";
            OpenPicker(L10n.Get("Resolution"), modes.Select((m, i) => (m.Replace("x", " × ") + (i == 0 && !DeviceProfile.IsLivingRoom ? L10n.Get("NativeSuffix") : ""), m == cur, (Action)(() =>
            {
                var p = m.Split('x');
                ChangeMenuDisplay(int.Parse(p[0]), int.Parse(p[1]), (int)(Num(Obj(st, "disp"), "hz") ?? 0));
            }))).ToList());
        }

        /// <summary>RSR's sharpness along its range, 0 to 1, while RSR is on (null: off).</summary>
        private static double? MenuRsrSharpness()
        {
            var f = AmdGraphics.Read().Rsr;
            return f.On && f.Max > f.Min ? (double)(f.Sharpness - f.Min) / (f.Max - f.Min) : null;
        }

        private static string MenuRsrSharpnessLabel() => MenuRsrSharpness() is double v ? $"{Math.Round(100 * v):0}%" : "—";

        /// <summary>RSR's sharpness a tenth of its range up or down, while RSR is on.</summary>
        private void MenuStepRsrSharpness(int dir)
        {
            var f = AmdGraphics.Read().Rsr;
            if (f.On) MenuGfxResult(AmdGraphics.SetRsr(null, Math.Clamp(f.Sharpness + dir * Math.Max(1, (f.Max - f.Min) / 10), f.Min, f.Max)));
        }

        /// <summary>CPU boost on or off (the Device card's switch, the CPU boost tile).</summary>
        private void MenuToggleCpuBoost()
        {
            if (Bool(Obj(_menuState, "sys"), "boost") is not bool b) return;
            if (CommandCenterBridge.Run(new JsonObject { ["t"] = "boost", ["on"] = !b }) != null) ShowToast(L10n.Get("CpuBoostNotChanged"));
            else Local(s2 => Sub(s2, "sys")["boost"] = !b);
        }

        /// <summary>The fan mode (FanProfiles), shown at once and sent as the widget sends it.</summary>
        private void MenuSetFanMode(string id)
        {
            Local(s2 => Sub(s2, "sys")["fanMode"] = id);
            CommandCenterBridge.Run(new JsonObject { ["t"] = "fanMode", ["v"] = id });
        }

        /// <summary>The Fan mode tile: the next fan mode, round to the first after the last.</summary>
        private void MenuCycleFanMode()
        {
            var fans = FanProfiles.Choices;
            int i = Array.FindIndex(fans, x => x.Id == FanProfiles.Normalize(Str(Obj(_menuState, "sys"), "fanMode")));
            MenuSetFanMode(fans[ScarlettMenu.NextInCycle(fans.Length, i)].Id);
        }

        private static string MenuChargeLimitLabel(JsonObject st) => $"{Num(Obj(st, "sys"), "charge") ?? 100:0}%";

        /// <summary>The battery's charge limit (the Battery card's choices, the Charge limit tile).</summary>
        private void MenuSetChargeLimit(int percent)
        {
            Local(s2 => Sub(s2, "sys")["charge"] = percent);
            CommandCenterBridge.Run(new JsonObject { ["t"] = "charge", ["v"] = percent });
        }

        /// <summary>The Charge limit tile: the next limit the device offers, round to the first after the last.</summary>
        private void MenuCycleChargeLimit()
        {
            var limits = Services.Devices.Handheld.ChargeLimitChoices;
            int i = Array.IndexOf(limits, (int)(Num(Obj(_menuState, "sys"), "charge") ?? 100));
            MenuSetChargeLimit(limits[ScarlettMenu.NextInCycle(limits.Length, i)]);
        }

        /// <summary>The performance overlay is showing (a style other than Off): its position and size apply.</summary>
        private static bool MenuOverlayShowing(JsonObject st) => (Str(Obj(st, "ov"), "style") ?? "") is not ("" or "off");

        private static string MenuOverlayPositionName(JsonObject st) =>
            L10n.Get(MenuOverlayPos.FirstOrDefault(x => x.Id == (Str(Obj(st, "ov"), "pos") ?? "")).Key ?? "TopRight");

        /// <summary>Where the performance overlay sits, in a list over the menu (the overlay card's Position row, the tile).</summary>
        private void MenuPickOverlayPosition()
        {
            var st = _menuState; if (st == null) return;
            string pos = Str(Obj(st, "ov"), "pos") ?? "";
            OpenPicker(L10n.Get("OverlayPosition"), MenuOverlayPos.Select(x => (L10n.Get(x.Key), pos == x.Id, (Action)(() => MenuSetOverlay("pos", x.Id)))).ToList());
        }
    }
}
