using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.System;

namespace Scarlett.Pages
{
    // The rows of a page as cards: a label and what it does at the left, and at the right a switch, a list, a slider, − and
    // +, or its value where the whole card is pressed (WindowSettingsRules.ControlOf). What a card shows is read again by
    // its entry in _reads, so a change only writes what differs and never takes the focus or a drag away.
    internal sealed partial class WindowSettingsPage
    {
        /// <summary>A row drawn, with the category it is in.</summary>
        private sealed record Line(PadRow Row, SettingsView.Category? Category);

        private const int FirstCards = 40;
        private const double SliderSteps = 1000;

        private IReadOnlyList<Line> _drawn = [];
        private readonly List<Action> _reads = new();
        private int _drawing;

        /// <summary>The rows of the page on top, or those the search finds under their categories' names.</summary>
        private List<Line> Lines()
        {
            if (Searching)
            {
                var found = new List<Line>();
                foreach (var category in _categories)
                {
                    var rows = RowsOf(category).Where(r => !r.Header && WindowSettingsRules.Matches(_search.Text, r.Label, r.Detail ?? r.PreviewDetail, category.Name)).ToList();
                    if (rows.Count == 0) continue;
                    found.Add(new Line(PadRow.Section(category.Name), category));
                    found.AddRange(rows.Select(row => new Line(row, category)));
                }
                if (found.Count == 0) found.Add(new Line(new PadRow { Label = L10n.Get("WindowNoSettings"), Fact = true }, null));
                return found;
            }
            if (_pages.Count == 1) return Current is { } current ? RowsOf(current).Select(row => new Line(row, current)).ToList() : [];
            var panel = _pages[^1].Panel;
            return DrawsItself(panel) ? [new Line(FullScreenRow(_pages[^1].Name, L10n.Get("WindowPageFullScreen")), Current)]
                : panel.List.Items.Select(row => new Line(row, Current)).ToList();
        }

        private static IReadOnlyList<PadRow> RowsOf(SettingsView.Category category) => category.CustomPage == null ? category.Rows
            : [category.Id == SettingsViewModel.ControllerId ? FullScreenRow(L10n.Get("WindowControllerButtons"), L10n.Get("WindowControllerButtonsDetail"))
                : FullScreenRow(category.Name, L10n.Get("WindowPageFullScreen"))];

        /// <summary>Stands for a page that is only in full screen; no row there has its label.</summary>
        private static PadRow FullScreenRow(string label, string detail) => new() { Label = label, Detail = detail, InFullScreen = true };

        /// <summary>The page is more than its rows, or takes presses of its own: full screen has it.</summary>
        private static bool DrawsItself(PadPanel panel) => panel.Body != null || panel.Extra != null || panel.ExtraInput != null || panel.List.MoveRow != null;

        // ── The page ────────────────────────────────────────────────────

        private void Clear()
        {
            _drawing++;
            _drawn = [];
            _reads.Clear();
            _cards.Children.Clear();
        }

        /// <param name="whole">Every card at once, however many.</param>
        private void Draw(IReadOnlyList<Line> lines, bool keepPlace, bool whole = false)
        {
            double at = keepPlace ? _scroll.VerticalOffset : 0;
            string? focused = keepPlace ? FocusedCard() : null;
            Clear();
            _drawn = lines;
            int drawing = _drawing;
            // A long page (every game, a full folder) comes in parts, unless it has to be back at its place at once.
            int done = AddCards(0, whole || at > 0 || focused != null ? lines.Count : FirstCards);
            if (done < lines.Count) More();
            _cards.UpdateLayout();
            _scroll.ChangeView(null, at, null, disableAnimation: true);
            if (focused != null) FocusCard(focused);

            void More() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_closed || drawing != _drawing) return;
                done = AddCards(done, FirstCards);
                if (done < lines.Count) More();
            });
        }

        private int AddCards(int from, int count)
        {
            int to = Math.Min(_drawn.Count, from + count);
            for (int i = from; i < to; i++) _cards.Children.Add(Card(_drawn[i], first: i == 0));
            return to;
        }

        /// <summary>Every card reads its row again.</summary>
        private void Update()
        {
            if (_closed || _rebuildDue || _drawDue) return; // the rows are about to be others
            foreach (var read in _reads.ToArray()) read();
        }

        private string? FocusedCard()
        {
            var element = XamlRoot == null ? null : FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            while (element != null && element != _cards)
            {
                if (element is FrameworkElement { Tag: PadRow row }) return row.Label;
                element = VisualTreeHelper.GetParent(element);
            }
            return null;
        }

        private FrameworkElement? CardOf(string label) =>
            _cards.Children.OfType<FrameworkElement>().FirstOrDefault(card => card.Tag is PadRow row && row.Label == label && !row.Header);

        private void FocusCard(string label)
        {
            if (CardOf(label) is not { } card) return;
            var target = card as Control ?? FocusManager.FindFirstFocusableElement(card) as Control;
            target?.Focus(FocusState.Programmatic);
        }

        /// <summary>To a row by its label: in view, with the focus.</summary>
        private void FindRow(string label)
        {
            if (CardOf(label) == null && _cards.Children.Count < _drawn.Count) Draw(_drawn, keepPlace: false, whole: true);
            _cards.UpdateLayout();
            CardOf(label)?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.3 });
            FocusCard(label);
        }

        // ── What a card does ────────────────────────────────────────────

        /// <param name="pressed">The row was pressed as A presses it in full screen: a page that opens came from it.</param>
        private void Do(Line line, Action run, bool pressed = false)
        {
            if (_closed) return;
            if (Searching && line.Category is { } category) Enter(category.Id);
            _pressed = pressed ? line.Row.Label : null;
            run();
            Refresh();
        }

        /// <summary>The same place in full screen, with the row pressed there where it is one that is pressed.</summary>
        private void OpenInFullScreen(Line line)
        {
            if (Searching && line.Category is { } category) Enter(category.Id);
            var way = WindowSettingsRules.Way(_pages.Skip(1).Select(page => page.OpenedBy).ToList(), out bool whole);
            var row = line.Row;
            bool own = row.Invoke == null && !row.IsPicker && !row.IsSwitch; // FullScreenRow's
            string? target = whole && !own ? row.Label : null;
            var place = Place(way.FirstOrDefault() ?? target);
            bool press = target != null && row.Invoke != null;
            _openThere(shell => shell.ShowSettingsThere(place, way, target, press));
        }

        private void OpenChoices(Line line, FrameworkElement at)
        {
            var row = line.Row;
            int current = row.SelectedIndex;
            var menu = new MenuFlyout { XamlRoot = XamlRoot, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
            for (int i = 0; i < row.Options!.Count; i++)
            {
                int option = i;
                var item = new RadioMenuFlyoutItem { Text = row.Options[i], IsChecked = i == current };
                item.Click += (_, _) =>
                {
                    if (option != row.SelectedIndex || row.ChooseAgain?.Invoke(option) == true) Do(line, () => row.Choose!(option));
                };
                menu.Items.Add(item);
            }
            Hold();
            menu.Closed += (_, _) => LetGo();
            menu.ShowAt(at);
        }

        // ── Drawing a card ──────────────────────────────────────────────

        private static TextBlock Words(double size, Windows.UI.Color color, bool strong = false) => new()
        {
            FontSize = size, FontWeight = strong ? TypeRamp.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = Palette.Paint(color), TextWrapping = TextWrapping.Wrap,
        };

        /// <summary>A text that is only there while it says something, read again with the card.</summary>
        private void Says(Panel into, TextBlock text, Func<string?> read)
        {
            into.Children.Add(text);
            Reads(() =>
            {
                string said = read() ?? "";
                if (text.Text != said) text.Text = said;
                text.Visibility = said.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            });
        }

        private void Reads(Action read)
        {
            read();
            _reads.Add(read);
        }

        private FrameworkElement Card(Line line, bool first)
        {
            var row = line.Row;
            if (row.Header)
            {
                var heading = Words(TypeRamp.BodySmall, Palette.TextTertiary, strong: true);
                heading.Text = row.Label;
                heading.Margin = new Thickness(0, first ? 0 : 16, 0, 4);
                heading.Tag = row;
                AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
                return heading;
            }

            var control = WindowSettingsRules.ControlOf(row.InFullScreen, row.Fact, row.IsSwitch, row.IsPicker, row.Fraction != null, row.Adjust != null, row.Invoke != null);
            var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var label = Words(TypeRamp.BodySmall, Palette.Text, strong: !row.Fact);
            label.Text = row.Label;
            words.Children.Add(label);
            if (row.Summary != null) Says(words, Words(TypeRamp.Label, Palette.TextSecondary), row.Summary);
            if ((row.Detail ?? row.PreviewDetail) is { Length: > 0 } detail && detail != row.Label) Says(words, Words(TypeRamp.Label, Palette.TextTertiary), () => detail);
            if (row.Chips is { Count: > 0 }) words.Children.Add(Chips(row));
            if (row.Note != null) Says(words, Words(TypeRamp.Label, Palette.TextSecondary), row.Note);
            if (row.Blocked != null) Says(words, Words(TypeRamp.Label, Palette.Warning), row.Blocked);

            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            if (row.Busy is { } busy)
            {
                var ring = new ProgressRing { Width = 16, Height = 16 };
                right.Children.Add(ring);
                Reads(() =>
                {
                    ring.IsActive = busy();
                    ring.Visibility = ring.IsActive ? Visibility.Visible : Visibility.Collapsed;
                });
            }
            if (row.Tag != null) right.Children.Add(Tag(row));
            AddAction(line, right, row.XLabel, row.XAction);
            // The extra action of a row of full screen (a preset copied, signed in again) has a page there as well.
            if (!row.InFullScreen) AddAction(line, right, row.ExtraLabel, row.ExtraAction);
            AddControl(line, control, right);

            ContentControl card = control == SettingControl.Press ? new Button() : new ContentControl { IsTabStop = false };
            card.Content = new CardLine(row.IconOf != null ? Icon(row.IconOf, row.Glyph) : null, words, right) { MinHeight = 36 };
            card.Tag = row;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.Margin = new Thickness(row.Indent ? 24 : 0, 0, 0, 0);
            AutomationProperties.SetName(card, row.Label);
            FrameworkElement drawn = card;
            if (card is Button button)
            {
                button.Padding = new Thickness(16, 10, 16, 10);
                button.CornerRadius = Shape.CornerMedium;
                button.BorderThickness = new Thickness(0);
                button.Background = Palette.Paint(Palette.SurfaceRaised);
                button.Click += (_, _) => Do(line, row.Invoke!, pressed: true);
            }
            else
                drawn = new Border
                {
                    Child = card, Tag = row, Padding = new Thickness(16, 10, 16, 10), CornerRadius = Shape.CornerMedium,
                    Background = Palette.Paint(Palette.SurfaceRaised), Margin = card.Margin,
                };
            if (drawn != card) card.Margin = new Thickness(0);
            Reads(() =>
            {
                bool works = row.Enabled && (row.Fact || row.Selectable(settingsList: true));
                card.IsEnabled = works;
                double opacity = !works ? 0.55 : row.Dimmed?.Invoke() == true ? 0.6 : 1;
                if (drawn.Opacity != opacity) drawn.Opacity = opacity;
            });
            return drawn;
        }

        /// <summary>A card's icon, words and control in a line; a wide control goes under the words where they would get too little room.</summary>
        private sealed partial class CardLine : Panel
        {
            private const double Gap = 14, UnderGap = 8;
            private readonly UIElement? _icon;
            private readonly UIElement _words, _control;
            private bool _under;

            public CardLine(UIElement? icon, UIElement words, UIElement control)
            {
                (_icon, _words, _control) = (icon, words, control);
                if (icon != null) Children.Add(icon);
                Children.Add(words);
                Children.Add(control);
            }

            private double Left => _icon?.DesiredSize.Width ?? 0;
            private double Beside => _control.DesiredSize.Width is > 0 and var width ? width + Gap : 0;

            protected override Size MeasureOverride(Size room)
            {
                _icon?.Measure(room);
                _control.Measure(room);
                _under = WindowSettingsRules.Under(room.Width - Left, _control.DesiredSize.Width);
                _words.Measure(new Size(Math.Max(0, room.Width - Left - (_under ? 0 : Beside)), double.PositiveInfinity));
                double high = _under ? _words.DesiredSize.Height + UnderGap + _control.DesiredSize.Height : Math.Max(_words.DesiredSize.Height, _control.DesiredSize.Height);
                double wide = double.IsInfinity(room.Width) ? Left + _words.DesiredSize.Width + Beside : room.Width;
                return new Size(wide, Math.Max(high, _icon?.DesiredSize.Height ?? 0));
            }

            protected override Size ArrangeOverride(Size size)
            {
                double left = Left, control = _control.DesiredSize.Width;
                _icon?.Arrange(new Rect(0, 0, left, size.Height));
                if (_under)
                {
                    double words = _words.DesiredSize.Height;
                    _words.Arrange(new Rect(left, 0, Math.Max(0, size.Width - left), words));
                    _control.Arrange(new Rect(left, words + UnderGap, Math.Min(control, Math.Max(0, size.Width - left)), _control.DesiredSize.Height));
                }
                else
                {
                    _words.Arrange(new Rect(left, 0, Math.Max(0, size.Width - left - Beside), size.Height));
                    _control.Arrange(new Rect(Math.Max(0, size.Width - control), 0, control, size.Height));
                }
                return size;
            }
        }

        private void AddAction(Line line, Panel into, Func<string?>? label, Action? run)
        {
            if (label == null || run == null) return;
            var button = new Button { FontSize = TypeRamp.Label, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => Do(line, run);
            into.Children.Add(button);
            Reads(() =>
            {
                string? text = label();
                if (button.Content as string != text) button.Content = text;
                button.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            });
        }

        private void AddControl(Line line, SettingControl control, StackPanel into)
        {
            var row = line.Row;
            TextBlock Value(double most)
            {
                var text = Words(TypeRamp.BodySmall, Palette.TextSecondary);
                text.MaxWidth = most;
                text.TextAlignment = TextAlignment.Right;
                text.VerticalAlignment = VerticalAlignment.Center;
                if (row.Value is { } value) Says(into, text, value);
                return text;
            }
            switch (control)
            {
                case SettingControl.Switch:
                {
                    var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(toggle, row.Label);
                    toggle.Toggled += (_, _) =>
                    {
                        if (toggle.IsOn == row.IsOn!()) return; // read, not pressed
                        Do(line, () => row.Adjust?.Invoke(1));
                        // It may ask first, or wait for Windows: the switch says what is, not what was asked for.
                        if (toggle.IsOn != row.IsOn()) toggle.IsOn = row.IsOn();
                    };
                    Reads(() => { if (toggle.IsOn != row.IsOn!()) toggle.IsOn = row.IsOn(); });
                    into.Children.Add(toggle);
                    break;
                }
                case SettingControl.Choice:
                {
                    var text = new TextBlock { FontSize = TypeRamp.BodySmall, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
                    var button = new DropDownButton { Content = text, VerticalAlignment = VerticalAlignment.Center };
                    button.Click += (_, _) => OpenChoices(line, button);
                    Reads(() =>
                    {
                        string now = row.Value?.Invoke() ?? "";
                        if (text.Text == now) return;
                        text.Text = now;
                        AutomationProperties.SetName(button, $"{row.Label}, {now}");
                    });
                    into.Children.Add(button);
                    break;
                }
                case SettingControl.Slider:
                    Value(160);
                    into.Children.Add(Bar(line));
                    break;
                case SettingControl.Steps:
                {
                    RepeatButton Step(string glyph, int way)
                    {
                        var step = new RepeatButton
                        {
                            Content = new FontIcon { Glyph = glyph, FontSize = TypeRamp.Label }, Padding = new Thickness(10, 8, 10, 8), Delay = 400, Interval = 80,
                            VerticalAlignment = VerticalAlignment.Center,
                        };
                        AutomationProperties.SetName(step, $"{row.Label} {(way < 0 ? "−" : "+")}");
                        step.Click += (_, _) => Do(line, () => row.Adjust!(way));
                        return step;
                    }
                    into.Children.Add(Step("\uE738", -1));
                    var value = Value(220);
                    value.MinWidth = 56;
                    value.TextAlignment = TextAlignment.Center;
                    into.Children.Add(Step("\uE710", 1));
                    break;
                }
                case SettingControl.FullScreen:
                {
                    Value(220);
                    var there = new Button
                    {
                        VerticalAlignment = VerticalAlignment.Center,
                        Content = new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 8,
                            Children =
                            {
                                new FontIcon { Glyph = "\uE740", FontSize = TypeRamp.Label },
                                new TextBlock { Text = L10n.Get("WindowOpenFullScreen"), FontSize = TypeRamp.BodySmall },
                            },
                        },
                    };
                    AutomationProperties.SetName(there, $"{row.Label}, {L10n.Get("WindowOpenFullScreen")}");
                    there.Click += (_, _) => OpenInFullScreen(line);
                    into.Children.Add(there);
                    break;
                }
                default:
                    Value(row.Fact ? 420 : 280);
                    if (row.Fraction is { } full)
                    {
                        var gauge = new ProgressBar { Width = 140, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
                        Reads(() => gauge.Value = full());
                        into.Children.Add(gauge);
                    }
                    if (row.OpensPage) into.Children.Add(new FontIcon { Glyph = "\uE76C", FontSize = TypeRamp.Label, Foreground = Palette.Paint(Palette.TextTertiary) });
                    break;
            }
        }

        /// <summary>A slider over a row that only knows steps: a drag takes as many as bring it nearest (<see cref="SliderDrag"/>), a key takes one.</summary>
        private Slider Bar(Line line)
        {
            var row = line.Row;
            var slider = new Slider { Width = 180, Maximum = SliderSteps, StepFrequency = 1, IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(slider, row.Label);
            var drag = new SliderDrag();
            bool reading = false, dragging = false;
            void Read()
            {
                if (dragging) return; // the knob is under the pointer
                reading = true;
                slider.Value = row.Fraction!() * SliderSteps;
                reading = false;
            }
            void Over()
            {
                if (!dragging) return;
                dragging = false;
                Read();
                LetGo();
            }
            slider.ValueChanged += (_, e) =>
            {
                if (!reading) Do(line, () => drag.To(e.NewValue / SliderSteps, row.Fraction!, row.Adjust!));
            };
            slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) =>
            {
                if (dragging) return;
                dragging = true;
                Hold();
            }), true);
            slider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Over()), true);
            slider.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => Over()), true);
            slider.Unloaded += (_, _) => Over();
            slider.PreviewKeyDown += (_, e) =>
            {
                int way = e.Key switch { VirtualKey.Left or VirtualKey.Down => -1, VirtualKey.Right or VirtualKey.Up => 1, _ => 0 };
                if (way == 0) return;
                e.Handled = true;
                Do(line, () => row.Adjust!(way));
            };
            Reads(Read);
            return slider;
        }

        private FrameworkElement Tag(PadRow row)
        {
            var text = Words(TypeRamp.Caption, Palette.TextBody, strong: true);
            var tag = new Border
            {
                Child = text, Padding = new Thickness(8, 2, 8, 2), CornerRadius = Shape.CornerSmall, Background = Palette.Paint(Palette.SurfaceFocused),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Reads(() =>
            {
                string? said = row.Tag!();
                tag.Visibility = said == null ? Visibility.Collapsed : Visibility.Visible;
                text.Text = said ?? "";
                text.Foreground = row.TagLit?.Invoke() == true ? Palette.AccentBrush : Palette.SharedPaint(Palette.TextBody);
            });
            return tag;
        }

        private FrameworkElement Chips(PadRow row)
        {
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
            var texts = row.Chips!.Select(chip =>
            {
                var text = Words(TypeRamp.Caption, Palette.TextBody);
                text.Text = chip;
                chips.Children.Add(new Border { Child = text, Padding = new Thickness(8, 2, 8, 2), CornerRadius = Shape.CornerSmall, Background = Palette.Paint(Palette.SurfaceFocused) });
                return text;
            }).ToArray();
            Reads(() =>
            {
                int lit = row.ChipLit?.Invoke() ?? -1;
                for (int i = 0; i < texts.Length; i++) texts[i].Foreground = i == lit ? Palette.AccentBrush : Palette.SharedPaint(Palette.TextBody);
            });
            return chips;
        }

        /// <summary>The icon Windows shows for an app or a file, over the row's glyph until it is read.</summary>
        private FrameworkElement Icon(string item, string? glyph)
        {
            var image = new Image { Width = 24, Height = 24 };
            var under = new FontIcon { Glyph = glyph ?? "", FontSize = TypeRamp.Subtitle, Foreground = Palette.Paint(Palette.TextSecondary) };
            _ = LoadAsync();
            return new Grid { Width = 28, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Children = { under, image } };

            async Task LoadAsync()
            {
                try
                {
                    if (!RowIcons.TryKept(item, out var icon)) icon = await RowIcons.GetAsync(item, this);
                    if (icon == null || _closed) return;
                    var bitmap = new WriteableBitmap(icon.Width, icon.Height);
                    using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(icon.Pixels, 0, icon.Pixels.Length);
                    bitmap.Invalidate();
                    image.Source = bitmap;
                    under.Visibility = Visibility.Collapsed;
                }
                catch (Exception ex) { DebugLogger.Log($"[Window] icon of {item} failed: {ex.Message}"); }
            }
        }
    }
}
