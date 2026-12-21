using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using static Scarlett.Surfaces.GameMenuState;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The brightness and volume sliders: a column down the left of Quick access's card, over a game and over Home, and
    /// down the left of the in-game menu's page, on every tab. The right stick changes the lit one from anywhere in the
    /// menu (up and down the level, left and right which one); the D-pad gets to them from the left-hand column, and a
    /// finger or the mouse drags them. A on the volume mutes. They are the device's own levels, one for everything:
    /// nothing here is kept per game. What shows and what is lit is <see cref="LevelSliders"/>'s.
    /// </summary>
    internal sealed partial class GameMenuSurface
    {
        // Until the menu has read its state once, a device with a screen of its own is taken to report its brightness. What
        // it last showed holds from one opening to the next, so the card is as wide from the start.
        private readonly LevelSliders _levels = new(LevelSliders.For(DeviceProfile.IsLivingRoom, brightness: true));
        private readonly List<LevelView> _levelViews = new();
        /// <summary>The sliders' column in the menu showing now; the frame makes it (NewLevelHost), FillLevels fills it.</summary>
        private Border? _levelHost;
        /// <summary>The board is being edited where there is no room for the column beside the edit panel.</summary>
        private bool _levelsAside;
        private LevelDrag? _levelDrag;
        private DispatcherQueueTimer? _levelDragTimer;
        /// <summary>While a finger drags, the level goes out this often at most (each write asks the screen or Windows).</summary>
        private const int LevelSendMs = 80;

        /// <summary>One slider as drawn: its value over its track, its icon under it.</summary>
        private sealed class LevelView
        {
            public required LevelSlider Slider { get; init; }
            /// <summary>The whole column; its edge is the focus ring.</summary>
            public required Border El { get; init; }
            public required TextBlock Value { get; init; }
            public required Border Track { get; init; }
            public required Border Fill { get; init; }
            public required FontIcon Icon { get; init; }
            private double _level;

            /// <summary>The fill glides to this level (the first one it is given shows at once).</summary>
            public void Show(double level) => SliderMotion.To(this, level, Draw);

            /// <summary>The fill again at the level it shows, once the track has a size.</summary>
            public void Redraw() => Draw(_level);

            private void Draw(double level)
            {
                _level = level;
                Fill.Height = LevelSliders.FillHeight(level, Track.ActualHeight, Track.Width);
            }
        }

        /// <summary>A slider under a finger: what it was last dragged to and not sent yet.</summary>
        private sealed class LevelDrag
        {
            public required LevelView View { get; init; }
            public required uint Pointer { get; init; }
            public int? Unsent { get; set; }
        }

        // ── The column ──────────────────────────────────────────────────

        // The room at the column's sides and between its two sliders.
        private const double LevelPad = 8, LevelGap = 4;

        /// <summary>How wide the column is now: the token's width with both sliders, narrower with the volume alone, 0 while it is set aside.</summary>
        private double LevelsWidth => _levelsAside ? 0
            : _levels.Shown.Count > 1 ? Metrics.GameMenu.LevelColumnWidth
            : (Metrics.GameMenu.LevelColumnWidth - 2 * LevelPad - LevelGap) / 2 + 2 * LevelPad;

        /// <summary>
        /// The column's place, for the menu's frame to put at its left: as tall as the frame, a hairline between it and the
        /// page. <paramref name="top"/> and <paramref name="foot"/> are the frame's own margins there.
        /// </summary>
        private static Border NewLevelHost(double top, double foot, Microsoft.UI.Xaml.Media.Brush? background = null) => new()
        {
            Padding = new Thickness(LevelPad, top, LevelPad - 1, foot), Background = background,
            BorderBrush = Paint(Palette.LightAt(Theming.Opacity.Fill)), BorderThickness = new Thickness(0, 0, 1, 0),
        };

        /// <summary>The sliders side by side in the column, and the stick that changes them under them.</summary>
        private void FillLevels()
        {
            if (_levelHost is not { } host) return;
            EndLevelDrag();
            _levelViews.Clear();
            var columns = new Grid { ColumnSpacing = LevelGap };
            foreach (var slider in _levels.Shown)
            {
                var view = NewLevelView(slider);
                columns.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(view.El, _levelViews.Count);
                columns.Children.Add(view.El);
                _levelViews.Add(view);
            }
            var content = new Grid { RowSpacing = 10 };
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(columns);
            var stick = KeyGlyph("RS");
            stick.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(stick, 1);
            content.Children.Add(stick);
            host.Child = content;
            host.Width = LevelsWidth;
            MarkLevels();
            if (_tourMenuShowing)
                foreach (var view in _levelViews) ShowLevel(view, view.Slider == LevelSlider.Brightness ? 60 : 50, muted: false); // the tour's sample
            else if (_menuState is { } st) UpdateLevelValues(st);
        }

        /// <summary>Another number of sliders, or the column set aside or back: the card, its window and the page follow its width.</summary>
        private void FitLevels()
        {
            if (_levelHost is not { } host) return;
            host.Width = LevelsWidth;
            host.Visibility = _levelsAside ? Visibility.Collapsed : Visibility.Visible;
            if (_menuSidebar != null) _menuSidebar.Width = CardWidth;
            FitMenuList();
            FitQuickWindowToBoard();
        }

        /// <summary>
        /// While Command Center's board is edited the sliders stay where they are, unless the card, the edit panel beside
        /// it and the column don't fit the screen together (a large Interface size): then the column is away until it ends.
        /// </summary>
        private void MakeRoomForBoardPanel(bool editing)
        {
            _levels.Leave();
            double room = _menuRoom > 0 ? _menuRoom : InterfaceScale.DesignWidth;
            bool aside = editing && 2 * _menuSidebarWidth + 3 * QuickCardMargin + LevelsWidth > room;
            if (aside == _levelsAside) return;
            _levelsAside = aside;
            FitLevels();
        }

        /// <summary>The menu lets go of the column (it closed, or is built again).</summary>
        private void ForgetLevels()
        {
            EndLevelDrag();
            _levels.Leave();
            _levelHost = null;
            _levelsAside = false;
            _levelViews.Clear();
        }

        private LevelView NewLevelView(LevelSlider slider)
        {
            double wide = Metrics.GameMenu.LevelTrackWidth;
            var value = new TextBlock { Text = "—", FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            var fill = new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = wide, CornerRadius = Shape.PillCorner(wide) };
            var track = new Border
            {
                Width = wide, HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = Shape.PillCorner(wide),
                Background = Paint(Palette.LightAt(Theming.Opacity.Strong)), Child = fill,
            };
            // A finger may take hold anywhere across the column, not only on the track.
            var hold = new Border { Background = Paint(Palette.Clear), Child = track };
            var icon = new FontIcon { Glyph = LevelGlyph(slider, muted: false), FontSize = TypeRamp.Subtitle, HorizontalAlignment = HorizontalAlignment.Center };
            var iconHold = new Border { Background = Paint(Palette.Clear), Child = icon, Padding = new Thickness(0, 8, 0, 4) };

            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition());
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowSpacing = 6;
            content.Children.Add(value);
            Grid.SetRow(hold, 1);
            content.Children.Add(hold);
            Grid.SetRow(iconHold, 2);
            content.Children.Add(iconHold);
            var el = new Border
            {
                Child = content, CornerRadius = Shape.CornerXL, Padding = new Thickness(0, 6, 0, 2), Background = Paint(Palette.Clear),
                BorderThickness = Shape.FocusRingThicknessLarge, BorderBrush = _menuNoEdge,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(el, L10n.Get(slider == LevelSlider.Brightness ? "Brightness" : "Volume"));
            var view = new LevelView { Slider = slider, El = el, Value = value, Track = track, Fill = fill, Icon = icon };
            track.SizeChanged += (_, _) => view.Redraw();
            if (_tourMenuShowing) return view;
            hold.PointerPressed += (_, e) => PressLevel(view, hold, e);
            hold.PointerMoved += (_, e) => { if (_levelDrag is { } drag && drag.View == view && drag.Pointer == e.Pointer.PointerId) DragLevel(view, e); };
            hold.PointerReleased += (_, e) => { if (_levelDrag is { } drag && drag.View == view && drag.Pointer == e.Pointer.PointerId) hold.ReleasePointerCapture(e.Pointer); };
            hold.PointerCaptureLost += (_, _) => { if (_levelDrag?.View == view) EndLevelDrag(); };
            if (slider == LevelSlider.Volume)
                iconHold.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    if (!LevelsTakeInput) return;
                    _levels.Light(LevelSlider.Volume);
                    MuteFromLevels();
                };
            return view;
        }

        private static string LevelGlyph(LevelSlider slider, bool muted) => slider == LevelSlider.Brightness ? "\uE706" : muted ? "\uE74F" : "\uE767";

        /// <summary>The lit slider in the accent, the other quieter; the ring round it while the cursor is on it.</summary>
        private void MarkLevels()
        {
            foreach (var view in _levelViews)
            {
                bool lit = view.Slider == _levels.Lit;
                view.Fill.Background = lit ? Palette.AccentBrush : Paint(Palette.TextTertiary);
                view.Value.Foreground = view.Icon.Foreground = Paint(lit ? Palette.Text : Palette.TextSecondary);
                view.El.BorderBrush = lit && _levels.Focused ? Palette.FocusRingBrush : _menuNoEdge;
            }
        }

        // ── Values ──────────────────────────────────────────────────────

        private static double? LevelOf(JsonObject st, LevelSlider slider) => slider == LevelSlider.Brightness ? MenuBrightness(st) : MenuVolume(st);

        /// <summary>The levels as the menu's state has them; Brightness comes or goes as the screen reports one.</summary>
        private void UpdateLevels(JsonObject st)
        {
            if (_levelHost == null || _tourMenuShowing) return;
            if (_levels.Show(LevelSliders.For(DeviceProfile.IsLivingRoom, MenuBrightness(st) != null)))
            {
                FillLevels();
                FitLevels();
            }
            else UpdateLevelValues(st);
        }

        private void UpdateLevelValues(JsonObject st)
        {
            foreach (var view in _levelViews)
                ShowLevel(view, LevelOf(st, view.Slider), view.Slider == LevelSlider.Volume && Bool(Obj(st, "sys"), "mute") == true);
        }

        private static void ShowLevel(LevelView view, double? level, bool muted)
        {
            view.Value.Text = level is not double l ? "—" : view.Slider == LevelSlider.Brightness ? $"{l:0}%" : $"{l:0}";
            view.Icon.Glyph = LevelGlyph(view.Slider, muted);
            view.Fill.Opacity = muted ? 0.4 : 1;
            view.Show(level ?? 0);
        }

        /// <summary>The level 5 up or down, knocking against the end when it can't go further.</summary>
        private void StepLevel(LevelSlider slider, int dir)
        {
            if (_menuState is not { } st || LevelOf(st, slider) is not double before) return;
            if (ThemePreview.Holds(PreviewGate.QuickAccessChange)) return;
            if (slider == LevelSlider.Brightness) MenuStepBrightness(dir);
            else MenuStepVolume(dir);
            if (LevelOf(st, slider) == before) { if (_levelViews.FirstOrDefault(v => v.Slider == slider) is { } view) SliderMotion.Bump(view.Track, dir, upright: true); }
            else UiSound.Play(ElementSoundKind.Focus);
        }

        /// <summary>The sound off, or on again (the volume slider's A and its icon, the System tab's row).</summary>
        private void MenuToggleMute()
        {
            bool on = !(Bool(Obj(_menuState, "sys"), "mute") ?? false);
            Local(st => Sub(st, "sys")["mute"] = on);
            CommandCenterBridge.Run(new JsonObject { ["t"] = "mute", ["on"] = on });
        }

        private void MuteFromLevels()
        {
            UpdateMenuFocus();
            if (_menuState == null || ThemePreview.Holds(PreviewGate.QuickAccessChange)) return;
            MenuToggleMute();
            UiSound.Play(ElementSoundKind.Invoke);
        }

        // ── The controller ──────────────────────────────────────────────

        /// <summary>The sliders are there to be used: the menu is open with nothing over it.</summary>
        private bool LevelsTakeInput =>
            _menuOpen && !_menuResuming && !_tourMenuShowing && _picker == null && _menuAsk == null && _menuClose == ""
            && !(_homeMenuClosing != null && _homeMenuClosing == _menuVisuals)
            && _levelHost != null && !_levelsAside;

        /// <summary>
        /// The right stick, from anywhere in the menu: up and down change the lit slider, left and right light the other
        /// one. The cursor stays where it is.
        /// </summary>
        public void PushLevel(PadButton direction)
        {
            if (!LevelsTakeInput) return;
            if (direction is PadButton.Up or PadButton.Down) StepLevel(_levels.Lit, direction == PadButton.Up ? 1 : -1);
            else if (_levels.Move(direction == PadButton.Right ? 1 : -1))
            {
                MarkLevels();
                UiSound.Play(ElementSoundKind.Focus);
            }
        }

        /// <summary>Left from the menu's left-hand column: the cursor goes onto the sliders.</summary>
        private void EnterLevels()
        {
            if (!LevelsTakeInput) return;
            _levels.Enter();
            UpdateMenuFocus();
            UiSound.Play(ElementSoundKind.Focus);
        }

        /// <summary>
        /// A press while the cursor is on the sliders: up and down change the level, left goes to the slider before, right
        /// to the next one or back to where the cursor was in the menu, A mutes on the volume.
        /// </summary>
        private void LevelInput(PadButton b)
        {
            switch (b)
            {
                case PadButton.Up or PadButton.Down:
                    StepLevel(_levels.Lit, b == PadButton.Up ? 1 : -1);
                    return;
                case PadButton.Left or PadButton.Right:
                    if (!_levels.Move(b == PadButton.Right ? 1 : -1))
                    {
                        if (b == PadButton.Left) return;
                        _levels.Leave();
                    }
                    UpdateMenuFocus();
                    UiSound.Play(ElementSoundKind.Focus);
                    return;
                case PadButton.A when _levels.Lit == LevelSlider.Volume:
                    MuteFromLevels();
                    return;
            }
        }

        // ── A finger, or the mouse ──────────────────────────────────────

        private void PressLevel(LevelView view, UIElement hold, PointerRoutedEventArgs e)
        {
            e.Handled = true;
            if (_levelDrag != null || !LevelsTakeInput || _menuState is not { } st || LevelOf(st, view.Slider) == null) return;
            if (ThemePreview.Holds(PreviewGate.QuickAccessChange) || !hold.CapturePointer(e.Pointer)) return;
            _levelDrag = new LevelDrag { View = view, Pointer = e.Pointer.PointerId };
            _levels.Light(view.Slider);
            UpdateMenuFocus();
            if (_levelDragTimer == null)
            {
                var timer = _levelDragTimer = DispatcherQueue.CreateTimer();
                _host.Lifetime.Defer(timer.Stop, "the sliders' drag timer");
                timer.Interval = TimeSpan.FromMilliseconds(LevelSendMs);
                timer.IsRepeating = true;
                timer.Tick += (_, _) => SendDraggedLevel();
            }
            DragLevel(view, e);
            SendDraggedLevel();
            _levelDragTimer.Start();
        }

        private void DragLevel(LevelView view, PointerRoutedEventArgs e)
        {
            e.Handled = true;
            if (_levelDrag is not { } drag || _menuState is not { } st) return;
            int level = LevelSliders.LevelAt(e.GetCurrentPoint(view.Track).Position.Y, view.Track.ActualHeight, view.Track.Width);
            if (LevelOf(st, view.Slider) == level) return;
            // The sliders alone follow the finger: the rest of the menu doesn't show these levels.
            _menuLocalAt = DateTime.UtcNow;
            if (view.Slider == LevelSlider.Brightness) Sub(st, "disp")["bright"] = level;
            else Sub(st, "sys")["vol"] = level;
            drag.Unsent = level;
            UpdateLevelValues(st);
        }

        /// <summary>The level the finger is at now, if it hasn't gone out yet.</summary>
        private void SendDraggedLevel()
        {
            if (_levelDrag is not { Unsent: { } level } drag) return;
            drag.Unsent = null;
            _menuLocalAt = DateTime.UtcNow;
            CommandCenterBridge.Run(new JsonObject { ["t"] = drag.View.Slider == LevelSlider.Brightness ? "brightness" : "volume", ["v"] = level });
        }

        private void EndLevelDrag()
        {
            if (_levelDrag == null) return;
            SendDraggedLevel();
            _levelDrag = null;
            _levelDragTimer?.Stop();
        }
    }
}
