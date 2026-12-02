using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Controls
{
    internal sealed class SettingsView : Grid
    {
        internal sealed record Category(string Name, string Glyph, IReadOnlyList<PadRow> Rows);

        private sealed record Page(string Name, PadPanel Panel, string? Detail, bool Wide)
        {
            public double ScrollOffset { get; set; }
        }

        private static readonly SolidColorBrush Surface = Brush(26, 29, 27);
        private static readonly SolidColorBrush Divider = Brush(44, 49, 45);
        private readonly PadList _rail = new();
        private readonly Grid _pages = new();
        private readonly TextBlock _breadcrumb = new()
        {
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            MaxLines = 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(12, 0, 0, 12),
        };
        private readonly StackPanel _preview = new() { Spacing = 12 };
        private readonly Border _previewPane;
        private readonly ColumnDefinition _previewColumn = new() { Width = new GridLength(0.9, GridUnitType.Star) };
        private readonly PadPanel _host;
        private readonly Page[] _categories;
        private readonly List<Page> _history = new();
        private bool _onRail = true;
        private bool _editingValue;

        public PadPanel ActivePage => _history[^1].Panel;
        private bool CanEditValue => ActivePage.List.Current is { Adjust: not null, Invoke: null };

        public SettingsView(PadPanel host, IReadOnlyList<Category> categories)
        {
            _host = host;
            _categories = categories.Select(category =>
            {
                var panel = new PadPanel(PanelSide.Full, "", category.Name, settingsRows: true);
                panel.List.SetRows(category.Rows);
                panel.Embed();
                return new Page(category.Name, panel, null, false);
            }).ToArray();

            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(198) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            ColumnDefinitions.Add(_previewColumn);
            ColumnSpacing = 18;

            var rail = new Border
            {
                BorderBrush = Divider,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(0, 0, 12, 0),
                Child = _rail,
            };
            Children.Add(rail);

            var menu = new Grid();
            menu.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            menu.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            menu.Children.Add(_breadcrumb);
            SetRow(_pages, 1);
            menu.Children.Add(_pages);
            SetColumn(menu, 1);
            Children.Add(menu);

            _previewPane = new Border
            {
                Background = Surface,
                Padding = new Thickness(20),
                CornerRadius = new CornerRadius(10),
                IsHitTestVisible = false,
                Child = new ScrollViewer
                {
                    Content = _preview,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalScrollMode = ScrollMode.Disabled,
                },
            };
            SetColumn(_previewPane, 2);
            Children.Add(_previewPane);

            _rail.SetRows(categories.Select(category => new PadRow { Label = category.Name, Glyph = category.Glyph }));
            _rail.Updated += SelectCategory;
            _rail.RowTapped += () =>
            {
                if (_history.Count == 1) SetRailFocus(true);
            };
            ShowPage(_categories[0]);
        }

        public bool Handle(PadButton button)
        {
            if (button is PadButton.LB or PadButton.RB)
            {
                int step = button == PadButton.LB ? -1 : 1;
                _rail.Select((_rail.Index + step + _categories.Length) % _categories.Length);
                return true;
            }

            // pages with their own controls (like the key picker) get the D-pad first
            if (!_onRail && !_editingValue && _history.Count > 1 && ActivePage.ExtraInput?.Invoke(button) == true) return true;

            if (_editingValue)
            {
                if (button is PadButton.A or PadButton.B) SetValueEditing(false);
                else if (button is PadButton.Left or PadButton.Right) ActivePage.Handle(button);
                return true;
            }

            if (button == PadButton.B || (button == PadButton.Left && !_onRail))
            {
                if (_history.Count > 1) ActivePage.Back?.Invoke();
                else if (!_onRail) SetRailFocus(true);
                else return false;
                return true;
            }

            if (!_onRail)
            {
                if (button == PadButton.A && CanEditValue)
                {
                    SetValueEditing(true);
                    return true;
                }
                if (button == PadButton.Right) return true;
                return ActivePage.Handle(button);
            }
            if (button is PadButton.A or PadButton.Right)
            {
                SetRailFocus(false);
                return true;
            }
            return _rail.Handle(button);
        }

        public void Push(PadPanel panel, string name, string? detail = null, bool wide = false)
        {
            RememberPage();
            panel.Embed();
            ShowPage(new Page(name, panel, detail, wide));
            UiSound.Play(ElementSoundKind.Show);
        }

        public void Back()
        {
            if (_history.Count <= 1) return;
            var closed = _history[^1];
            HidePage(closed);
            _history.RemoveAt(_history.Count - 1);
            closed.Panel.Hide();
            DisplayPage(_history[^1]);
            UiSound.Play(ElementSoundKind.Hide);
        }

        public void Refresh() => ActivePage.List.RefreshValues();

        private void SelectCategory()
        {
            if (_rail.Index < 0 || _history[0] == _categories[_rail.Index]) return;
            SetValueEditing(false);
            RememberPage();
            foreach (var page in _history.Skip(1)) page.Panel.Hide();
            _history.Clear();
            ShowPage(_categories[_rail.Index]);
        }

        private void RememberPage()
        {
            var page = _history[^1];
            page.ScrollOffset = page.Panel.List.ScrollOffset;
            HidePage(page);
        }

        private void HidePage(Page page)
        {
            page.Panel.List.Updated -= UpdatePreview;
            page.Panel.List.RowTapped -= FocusMenu;
            page.Panel.Visibility = Visibility.Collapsed;
            _pages.Children.Remove(page.Panel);
        }

        private void ShowPage(Page page)
        {
            _history.Add(page);
            DisplayPage(page);
        }

        private void DisplayPage(Page page)
        {
            page.Panel.Visibility = Visibility.Visible;
            _pages.Children.Add(page.Panel);
            page.Panel.List.Updated += UpdatePreview;
            page.Panel.List.RowTapped += FocusMenu;
            _breadcrumb.Text = string.Join("  ›  ", _history.Select(p => p.Name));
            _previewColumn.Width = page.Wide ? new GridLength(0) : new GridLength(0.9, GridUnitType.Star);
            _previewPane.Visibility = page.Wide ? Visibility.Collapsed : Visibility.Visible;
            SetRailFocus(_onRail);
            page.Panel.List.RefreshValues();
            page.Panel.List.RestoreScroll(page.ScrollOffset);
        }

        private void FocusMenu()
        {
            SetValueEditing(false);
            SetRailFocus(false);
        }

        private void SetValueEditing(bool editing)
        {
            if (_editingValue == editing) return;
            _editingValue = editing;
            ActivePage.List.SetValueEditing(editing);
            ActivePage.List.SetHighlight(true);
        }

        private void SetRailFocus(bool value)
        {
            _onRail = value;
            _rail.SetHighlight(value, rail: true);
            ActivePage.List.SetHighlight(!value);
            UpdateHints();
        }

        private void UpdateHints()
        {
            if (_editingValue) _host.SetHints(("←→", "Change value"), ("A / B", "Done"));
            else if (!_onRail && ActivePage.SettingsHints is { } hints) _host.SetHints(hints);
            else if (_onRail) _host.SetHints(("↑↓", "Move"), ("LB / RB", "Switch category"), ("A", "Open category"), ("B", "Close settings"));
            else if (_history.Count == 1)
                _host.SetHints(("LB / RB", "Switch category"), ("A", CanEditValue ? "Edit value" : "Select"), ("← / B", "Back to categories"));
            else if (ActivePage.List.Visibility == Visibility.Collapsed)
                _host.SetHints(("LB / RB", "Switch category"), ("B", "Back"));
            else _host.SetHints(("LB / RB", "Switch category"), ("A", "Select"), ("← / B", "Back"));
        }

        private void UpdatePreview()
        {
            UpdateHints();
            var page = _history[^1];
            if (page.Wide) return;
            var row = page.Panel.List.Current;
            _preview.Children.Clear();
            _preview.Children.Add(Text(page.Name, 14, dim: true));
            if (row != null) _preview.Children.Add(Text(row.Label, 21));

            var detail = row?.PreviewDetail ?? row?.Detail ?? page.Detail;
            if (!string.IsNullOrWhiteSpace(detail)) _preview.Children.Add(Text(detail, 16, dim: true));

            if (row?.Preview != null) _preview.Children.Add(row.Preview());
            else if (page.Panel.Preview != null) _preview.Children.Add(page.Panel.Preview());
            else if (row?.Value?.Invoke() is { Length: > 0 } value) _preview.Children.Add(Text(value, 16));
        }

        public static UIElement QuickResumePreview(string layout)
        {
            if (layout is not ("row" or "dock")) layout = "strip";
            var diagram = new Grid { Height = 156, Padding = new Thickness(12) };
            diagram.ColumnDefinitions.Add(new ColumnDefinition());
            diagram.ColumnDefinitions.Add(new ColumnDefinition());
            diagram.ColumnDefinitions.Add(new ColumnDefinition());
            diagram.RowDefinitions.Add(new RowDefinition());
            diagram.RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
            diagram.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });

            var gray = Brush(68, 75, 70);
            var green = Brush(91, 159, 105);
            var hero = new Border { Background = gray, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 4, 8) };
            SetColumnSpan(hero, layout == "dock" ? 2 : 3);
            diagram.Children.Add(hero);

            if (layout == "dock")
            {
                var dock = new StackPanel { Spacing = 5, Margin = new Thickness(2, 0, 0, 0) };
                for (int i = 0; i < 3; i++)
                    dock.Children.Add(new Border { Background = green, Height = 20, CornerRadius = new CornerRadius(3) });
                SetColumn(dock, 2);
                SetRowSpan(dock, 2);
                diagram.Children.Add(dock);
            }
            if (layout == "strip")
            {
                var strip = Cards(green, 3);
                SetRow(strip, 1);
                SetColumnSpan(strip, 2);
                diagram.Children.Add(strip);
            }
            var shelf = Cards(gray, 5, layout == "row" ? green : null);
            SetRow(shelf, 2);
            SetColumnSpan(shelf, 3);
            diagram.Children.Add(shelf);

            var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var (key, label) in new[] { ("strip", "Strip"), ("row", "Row"), ("dock", "Panel") })
            {
                modes.Children.Add(new Border
                {
                    Background = key == layout ? green : Divider,
                    Padding = new Thickness(10, 4, 10, 4),
                    CornerRadius = new CornerRadius(4),
                    Child = Text(label, 14, dark: key == layout),
                });
            }
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new Border { Background = Brush(17, 20, 18), CornerRadius = new CornerRadius(8), Child = diagram });
            panel.Children.Add(modes);
            return panel;
        }

        private static Grid Cards(Brush fill, int count, Brush? first = null)
        {
            var row = new Grid { ColumnSpacing = 4, Margin = new Thickness(0, 3, 0, 3) };
            for (int i = 0; i < count; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var card = new Border { Background = i == 0 ? first ?? fill : fill, CornerRadius = new CornerRadius(3) };
                SetColumn(card, i);
                row.Children.Add(card);
            }
            return row;
        }

        private static TextBlock Text(string text, double size, bool dim = false, bool dark = false) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = dim ? FontWeights.Normal : FontWeights.SemiBold,
            Opacity = dim ? 0.75 : 1,
            Foreground = new SolidColorBrush(dark ? Colors.Black : Colors.White),
            TextWrapping = TextWrapping.Wrap,
        };

        private static SolidColorBrush Brush(byte r, byte g, byte b) => new(ColorHelper.FromArgb(255, r, g, b));
    }
}
