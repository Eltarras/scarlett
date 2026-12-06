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
        /// <summary>
        /// A category of settings. <paramref name="Id"/> is stable (not localized): rebuilds find the current category by it.
        /// <paramref name="Summary"/>: a short line about its current state (under the rail entry; the hub's tile text).
        /// </summary>
        internal sealed record Category(string Id, string Name, string Glyph, IReadOnlyList<PadRow> Rows, Func<string>? Summary = null);

        /// <summary>
        /// A page in the middle column. <paramref name="Choices"/>: the picker row whose choice list this page is.
        /// <paramref name="Id"/>: the category's id, for a category page.
        /// </summary>
        private sealed record Page(string Name, PadPanel Panel, string? Detail, bool Wide, PadRow? Choices = null, string? Id = null)
        {
            public double ScrollOffset { get; set; }
        }

        private static readonly SolidColorBrush Surface = Brush(26, 29, 27);
        private static readonly SolidColorBrush Divider = Brush(44, 49, 45);
        private readonly PadList _rail = new() { DetailOnlyWhenFocused = true };
        /// <summary>The rail entries' summary lines, by category index (null: the category has none).</summary>
        private Func<string>?[] _summaries = Array.Empty<Func<string>?>();
        /// <summary>How the rail is laid out now (see <see cref="FitRail"/>): every summary, or only the selected one's.</summary>
        private (bool All, double Plain, double WithSummary) _railFit = (false, RailPlainRow, RailPlainRow);
        // Rail rows: a label alone is RailPlainRow high, a label with its summary at least RailSummaryRow.
        private const double RailPlainRow = 52, RailSummaryRow = 50, RailMinRow = 36, RailMaxRow = 54;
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
        /// <summary>The preview pane's text and picture; not hit-testable, like before.</summary>
        private readonly StackPanel _preview = new() { Spacing = 12, IsHitTestVisible = false };
        /// <summary>The focused row's extra action (Y) as a touch button, under the preview.</summary>
        private readonly Border _extraButton;
        private readonly TextBlock _extraLabel = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _previewPane;
        private readonly ColumnDefinition _previewColumn = new() { Width = new GridLength(0.9, GridUnitType.Star) };
        private readonly PadPanel _host;
        private readonly Func<IReadOnlyList<Category>> _build;
        private Page[] _categories;
        /// <summary>The categories as last built, for laying the rail out again without building them.</summary>
        private Category[] _lastBuilt = Array.Empty<Category>();
        private readonly List<Page> _history = new();
        private bool _onRail = true;
        private bool _editingValue;
        private bool _rebuilding;

        public PadPanel ActivePage => _history[^1].Panel;
        /// <summary>A stepper, or an older row with only <see cref="PadRow.Adjust"/>: A enters value editing (←/→ change it).</summary>
        private bool CanEditValue => ActivePage.List.Current is { Adjust: not null, Invoke: null, IsSwitch: false, IsPicker: false };
        /// <summary>The row whose extra action Y runs: on a choice list, the picker it belongs to.</summary>
        private PadRow? ExtraRow => _onRail ? null : _history[^1].Choices ?? ActivePage.List.Current;
        private string? ExtraLabel => ExtraRow?.ExtraAction != null ? ExtraRow.ExtraLabel?.Invoke() : null;

        /// <param name="build">Builds every category with its rows; called again by <see cref="Rebuild"/>. Empty categories are left out.</param>
        public SettingsView(PadPanel host, Func<IReadOnlyList<Category>> build)
        {
            _host = host;
            _build = build;
            _categories = BuildCategories(out var rail);

            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            ColumnDefinitions.Add(_previewColumn);
            ColumnSpacing = 18;

            var railBorder = new Border
            {
                BorderBrush = Divider,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(0, 0, 12, 0),
                Child = _rail,
            };
            Children.Add(railBorder);

            var menu = new Grid();
            menu.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            menu.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            menu.Children.Add(_breadcrumb);
            SetRow(_pages, 1);
            menu.Children.Add(_pages);
            SetColumn(menu, 1);
            Children.Add(menu);

            _extraButton = new Border
            {
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(ColorHelper.FromArgb(0x60, 255, 255, 255)),
                Background = new SolidColorBrush(ColorHelper.FromArgb(0x14, 255, 255, 255)),
                Padding = new Thickness(8, 5, 14, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Visibility = Visibility.Collapsed,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { PadPanel.Glyph("Y"), _extraLabel } },
            };
            _extraButton.Tapped += (_, e) =>
            {
                e.Handled = true;
                RunExtra();
            };
            _previewPane = new Border
            {
                Background = Surface,
                Padding = new Thickness(20),
                CornerRadius = new CornerRadius(10),
                Child = new ScrollViewer
                {
                    Content = new StackPanel { Spacing = 12, Children = { _preview, _extraButton } },
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalScrollMode = ScrollMode.Disabled,
                },
            };
            SetColumn(_previewPane, 2);
            Children.Add(_previewPane);

            ApplyRailFit(rail, 0);
            _rail.SizeChanged += (_, _) => FitRail();
            _rail.Updated += SelectCategory;
            _rail.RowTapped += () =>
            {
                if (_history.Count == 1) SetRailFocus(true);
            };
            ShowPage(_categories[0]);
        }

        private Page[] BuildCategories(out PadRow[] rail)
        {
            var categories = _build().Where(category => category.Rows.Count != 0).ToArray();
            _lastBuilt = categories;
            rail = RailRows(categories);
            return categories.Select(category => new Page(category.Name, CategoryPanel(category.Rows), null, false, Id: category.Id)).ToArray();
        }

        private PadRow[] RailRows(Category[] categories)
        {
            _summaries = categories.Select(category => category.Summary).ToArray();
            // A category with a summary gets a description line (possibly empty for now), filled in by RefreshSummary.
            return categories.Select(category => new PadRow
            {
                Label = category.Name, Glyph = category.Glyph,
                Detail = category.Summary == null ? null : Summary(category.Summary),
            }).ToArray();
        }

        private static string Summary(Func<string> summary)
        {
            try { return summary() ?? ""; }
            catch (Exception ex) { DebugLogger.Log($"[Settings] summary failed: {ex.Message}"); return ""; }
        }

        /// <summary>Re-read the summary line of one rail entry (-1: all of them).</summary>
        private void RefreshSummary(int index = -1)
        {
            for (int i = 0; i < _summaries.Length; i++)
                if ((index < 0 || i == index) && _summaries[i] is { } summary) _rail.SetDetail(i, Summary(summary));
        }

        /// <summary>
        /// Lay the rail out for the height it has: a summary under every entry when they all fit, otherwise only under the
        /// selected one, with the plain rows shortened (down to <see cref="RailMinRow"/>) so the rail doesn't scroll.
        /// </summary>
        private void FitRail()
        {
            var fit = RailFit(_rail.ActualHeight, _categories.Length);
            if (fit == _railFit || _rail.ActualHeight <= 0) return;
            _railFit = fit;
            _rebuilding = true;
            ApplyRailFit(RailRows(_lastBuilt), Math.Max(0, _rail.Index));
            _rebuilding = false;
        }

        private static (bool All, double Plain, double WithSummary) RailFit(double height, int count)
        {
            if (height <= 0 || count == 0) return (false, RailPlainRow, RailPlainRow);
            if (count * RailSummaryRow <= height)
            {
                double row = Math.Min(RailMaxRow, Math.Floor(height / count));
                return (true, row, row);
            }
            double plain = Math.Clamp(Math.Floor((height - RailSummaryRow) / Math.Max(1, count - 1)), RailMinRow, RailPlainRow);
            return (false, plain, Math.Max(plain, RailSummaryRow));
        }

        private void ApplyRailFit(PadRow[] rows, int index)
        {
            _rail.DetailOnlyWhenFocused = !_railFit.All;
            _rail.ItemHeight = _railFit.Plain;
            _rail.DetailItemHeight = _railFit.WithSummary;
            _rail.SetRows(rows, index);
        }

        private static PadPanel CategoryPanel(IReadOnlyList<PadRow> rows, int focus = 0)
        {
            var panel = new PadPanel(PanelSide.Full, "", "", settingsRows: true);
            panel.List.ShowFocusedDetail = true;
            panel.List.SetRows(rows, focus);
            panel.Embed();
            return panel;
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

            if (button == PadButton.Y && ExtraLabel != null)
            {
                RunExtra();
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
                // A category whose rows can't be used now (all blocked or facts) keeps the focus on the rail.
                if (ActivePage.List.Index >= 0) SetRailFocus(false);
                return true;
            }
            return _rail.Handle(button);
        }

        public void Push(PadPanel panel, string name, string? detail = null, bool wide = false) =>
            Push(new Page(name, panel, detail, wide));

        private void Push(Page page)
        {
            RememberPage();
            page.Panel.List.ShowFocusedDetail = true;
            page.Panel.Embed();
            ShowPage(page);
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

        public void Refresh()
        {
            ActivePage.List.RefreshValues();
            RefreshSummary();
        }

        /// <summary>
        /// Build every category again from the builder given at construction (rows that appear or vanish with the device
        /// profile or power control, categories that become empty or not). The current category and its focused row stay
        /// (matched by id and label), and so do any pages open on top of it; if the category is gone, the nearest one shows.
        /// </summary>
        internal void Rebuild()
        {
            var categories = _build().Where(category => category.Rows.Count != 0).ToArray();
            if (categories.Length == 0) return;
            _lastBuilt = categories;
            SetValueEditing(false);
            var old = _history[0];
            int oldIndex = Math.Max(0, Array.IndexOf(_categories, old));
            var oldRow = old.Panel.List.Current;
            int oldFocus = old.Panel.List.Index;
            bool showing = _history.Count == 1;
            if (showing) RememberPage();

            int index = Array.FindIndex(categories, category => category.Id == old.Id);
            bool kept = index >= 0;
            if (!kept) index = Math.Min(oldIndex, categories.Length - 1);
            _categories = categories.Select((category, i) =>
            {
                int focus = 0;
                if (i == index && kept)
                {
                    int byLabel = oldRow == null ? -1 : category.Rows.ToList().FindIndex(row => row.Label == oldRow.Label && !row.Header);
                    focus = byLabel >= 0 ? byLabel : oldFocus;
                }
                return new Page(category.Name, CategoryPanel(category.Rows, focus), null, false, Id: category.Id)
                {
                    ScrollOffset = i == index && kept ? old.ScrollOffset : 0,
                };
            }).ToArray();

            if (!kept)
            {
                // The open pages belonged to a category that no longer exists.
                foreach (var page in _history.Skip(1)) { HidePage(page); page.Panel.Hide(); }
                _history.Clear();
                _history.Add(_categories[index]);
                showing = true;
            }
            else _history[0] = _categories[index];

            _rebuilding = true;
            _railFit = RailFit(_rail.ActualHeight, categories.Length);
            ApplyRailFit(RailRows(categories), index);
            _rebuilding = false;
            if (showing) DisplayPage(_history[^1]);
            else UpdatePreview();
        }

        private void SelectCategory()
        {
            if (_rebuilding || _rail.Index < 0 || _history[0] == _categories[_rail.Index]) return;
            SetValueEditing(false);
            RememberPage();
            foreach (var page in _history.Skip(1)) page.Panel.Hide();
            _history.Clear();
            ShowPage(_categories[_rail.Index]);
        }

        /// <summary>
        /// A picker's options as a page of their own: the current one ticked and focused, the preview following the focus
        /// (nothing is applied while browsing); A or a tap picks, applies and goes back, B or ← goes back unchanged.
        /// </summary>
        private void OpenChoices(PadRow row)
        {
            if (!row.IsPicker) return;
            SetValueEditing(false);
            var options = row.Options!;
            int current = row.SelectedIndex;
            var panel = new PadPanel(PanelSide.Full, "", row.Label, settingsRows: true);
            panel.List.TapInvokes = true;
            panel.List.SetRows(options.Select((label, i) => new PadRow
            {
                Label = label,
                Value = () => i == current ? "✓" : "",
                Preview = row.PreviewOption == null && row.Preview == null ? null
                    : () => row.PreviewOption?.Invoke(i) ?? row.Preview?.Invoke() ?? Text(label, 16),
                Invoke = () =>
                {
                    Back();
                    if (i != row.SelectedIndex) row.Choose!(i);
                    Refresh();
                },
            }), current);
            panel.Back = Back;
            Push(new Page(row.Label, panel, row.PreviewDetail ?? row.Detail, false, row));
        }

        private void RunExtra()
        {
            if (ExtraRow is not { ExtraAction: { } action } || ExtraLabel == null) return;
            UiSound.Play(ElementSoundKind.Invoke);
            action();
            ActivePage.List.RefreshValues(); // redraws the preview and the hints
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
            page.Panel.List.ChoicesRequested -= OpenChoices;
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
            if (!_pages.Children.Contains(page.Panel)) _pages.Children.Add(page.Panel);
            page.Panel.List.Updated += UpdatePreview;
            page.Panel.List.RowTapped += FocusMenu;
            page.Panel.List.ChoicesRequested += OpenChoices;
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
            UpdateHints();
        }

        private void SetRailFocus(bool value)
        {
            _onRail = value;
            _rail.SetHighlight(value, rail: true);
            ActivePage.List.SetHighlight(!value);
            UpdateHints();
        }

        /// <summary>What A does on the focused row, for the hints.</summary>
        private string ActionHint()
        {
            var row = ActivePage.List.Current;
            if (row == null || _history[^1].Choices != null) return L10n.Get("Select");
            if (row.Invoke == null && row.IsSwitch) return L10n.Get(row.IsOn!() ? "TurnOff" : "TurnOn");
            if (row.Invoke == null && row.IsPicker) return L10n.Get(row.Options!.Count == 2 ? "Change" : "Choose");
            return CanEditValue ? L10n.Get("EditValue") : L10n.Get("Select");
        }

        private void UpdateHints()
        {
            if (_editingValue) _host.SetHints(("←→", L10n.Get("ChangeValue")), ("A / B", L10n.Get("Done")));
            else if (!_onRail && ActivePage.SettingsHints is { } hints) _host.SetHints(hints);
            else if (_onRail) _host.SetHints(("↑↓", L10n.Get("Move")), ("LB / RB", L10n.Get("SwitchCategory")), ("A", L10n.Get("OpenCategory")), ("B", L10n.Get("CloseSettings")));
            else if (ActivePage.List.Visibility == Visibility.Collapsed)
                _host.SetHints(("LB / RB", L10n.Get("SwitchCategory")), ("B", L10n.Get("Back")));
            else
            {
                var list = new List<(string, string)> { ("LB / RB", L10n.Get("SwitchCategory")), ("A", ActionHint()) };
                if (ExtraLabel is { } extra) list.Add(("Y", extra));
                list.Add(("← / B", L10n.Get(_history.Count == 1 ? "BackToCategories" : "Back")));
                _host.SetHints(list.ToArray());
            }
        }

        private void UpdatePreview()
        {
            UpdateHints();
            // A change on this category's pages can change its summary.
            RefreshSummary(Array.IndexOf(_categories, _history[0]));
            var page = _history[^1];
            if (page.Wide) return;
            var row = page.Panel.List.Current;
            _preview.Children.Clear();
            _preview.Children.Add(Text(page.Name, 14, dim: true));
            if (row != null) _preview.Children.Add(Text(row.Label, 21));

            var detail = row?.PreviewDetail ?? row?.Detail ?? page.Detail;
            if (!string.IsNullOrWhiteSpace(detail)) _preview.Children.Add(Text(detail, 16, dim: true));
            if (row?.Note?.Invoke() is { } note) _preview.Children.Add(Text(note, 14, dim: true));

            if (row?.Preview != null) _preview.Children.Add(row.Preview());
            else if (page.Panel.Preview != null) _preview.Children.Add(page.Panel.Preview());
            else if (page.Choices == null && row?.Value?.Invoke() is { Length: > 0 } value) _preview.Children.Add(Text(value, 16));

            string? extraLabel = ExtraLabel;
            _extraLabel.Text = extraLabel ?? "";
            _extraButton.Visibility = extraLabel == null ? Visibility.Collapsed : Visibility.Visible;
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
