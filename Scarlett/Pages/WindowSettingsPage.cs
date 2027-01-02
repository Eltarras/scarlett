using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Scarlett.Pages
{
    /// <summary>
    /// Settings in a window of its own, beside Scarlett's window: the categories and rows full screen has
    /// (<see cref="SettingsSurface.Categories"/>), drawn as ordinary switches, lists and buttons for a mouse and a keyboard
    /// (WindowSettingsPage.Rows.cs). A page a row opens is made as in full screen and its rows are drawn here the same way,
    /// while its panel waits unseen in <see cref="_panels"/>. A page that draws itself opens in full screen.
    /// Made when the window opens and closed for good with it (<see cref="Close"/>).
    /// </summary>
    internal sealed partial class WindowSettingsPage : Grid, ISettingsWindow
    {
        /// <summary>A page: a category's (the first), or one opened over it. <paramref name="OpenedBy"/>: the label of the row pressed for it, if one was.</summary>
        private sealed record Page(PadPanel Panel, string Name, string? Detail, string? OpenedBy);

        private static string? _lastCategory;

        private readonly Action<Action<ShellPage>> _openThere;
        private readonly TextBox _search = new() { Margin = new Thickness(12, 4, 12, 8) };
        private readonly ListView _list = new() { Padding = new Thickness(8, 0, 8, 8), SelectionMode = ListViewSelectionMode.Single };
        private readonly Button _back = new() { Padding = new Thickness(8), Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
        private readonly TextBlock _title = new()
        {
            FontSize = TypeRamp.TitleLarge, FontWeight = TypeRamp.SemiBold, Foreground = Palette.Paint(Palette.Text), TextWrapping = TextWrapping.Wrap,
        };
        private readonly TextBlock _detail = new()
        {
            FontSize = TypeRamp.BodySmall, Foreground = Palette.Paint(Palette.TextSecondary), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
        };
        private readonly StackPanel _cards = new() { Spacing = 4, Padding = new Thickness(24, 0, 24, 24), MaxWidth = 1000 };
        private readonly ScrollViewer _scroll;
        private readonly InfoBar _notice = new() { IsOpen = false };
        /// <summary>The panels of the pages open, unseen: they are in the window because some of them work from being loaded to being unloaded.</summary>
        private readonly Grid _panels = new() { Visibility = Visibility.Collapsed };
        private readonly DispatcherQueueTimer _searchSoon, _noticeOver;
        private readonly List<Page> _pages = new();
        private Func<IReadOnlyList<SettingsView.Category>> _build = () => [];
        private IReadOnlyList<SettingsView.Category> _categories = [];
        private string? _category;
        /// <summary>The label of the row pressed last: what a page that opens now was opened by.</summary>
        private string? _pressed;
        private bool _filling, _closed;
        /// <summary>Rows to build again, or only to draw again, once what is under way (a press, a drag, a list held open) is over.</summary>
        private bool _rebuildDue, _drawDue, _queued;
        private int _held;

        internal WindowSettingsPage(Action<Action<ShellPage>> openThere)
        {
            _openThere = openThere;
            RequestedTheme = ElementTheme.Dark;
            Background = Palette.Paint(Palette.SurfaceSunken);
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            RowDefinitions.Add(new RowDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
            ColumnDefinitions.Add(new ColumnDefinition());

            var bar = new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Padding = new Thickness(16, 0, 0, 0),
                Child = new TextBlock
                {
                    Text = L10n.Get("Settings"), FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, Foreground = Palette.Paint(Palette.Text),
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            SetColumnSpan(bar, 2);
            TitleBar = bar;

            var left = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
            SetRow(left, 1);
            SetRow(_list, 1);
            _search.PlaceholderText = L10n.Get("WindowFindSetting");
            left.Children.Add(_search);
            left.Children.Add(_list);

            _scroll = new ScrollViewer { Content = _cards, HorizontalScrollMode = ScrollMode.Disabled };
            _back.Content = new FontIcon { Glyph = "\uE72B", FontSize = TypeRamp.Body };
            AutomationProperties.SetName(_back, L10n.Get("Back"));
            ToolTipService.SetToolTip(_back, L10n.Get("Back"));
            var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _title, _detail } };
            SetColumn(words, 1);
            var head = new Grid
            {
                Padding = new Thickness(24, 16, 24, 12), MaxWidth = 1000,
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() }, Children = { _back, words },
            };
            SetRow(_scroll, 1);
            // Windows' own colours for it are see-through: something solid goes under them.
            var notice = new Border
            {
                Child = _notice, Background = Palette.Paint(Palette.SurfaceRaised), CornerRadius = Shape.CornerSmall,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 16), MaxWidth = 952,
            };
            SetRow(notice, 1);
            var right = new Grid
            {
                Background = Palette.Paint(Palette.Surface),
                RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { head, _scroll, notice, _panels },
            };
            SetRow(right, 1);
            SetColumn(right, 1);
            Children.Add(bar);
            Children.Add(left);
            Children.Add(right);

            _searchSoon = Timer(120, OnSearchSoon);
            _noticeOver = Timer(3000, OnNoticeOver);
            _search.TextChanged += OnSearch;
            _list.SelectionChanged += OnCategory;
            _back.Click += OnBack;
            AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKey), true);
            PointerPressed += OnPointer;
        }

        /// <summary>What moves the window.</summary>
        internal UIElement TitleBar { get; }

        private DispatcherQueueTimer Timer(int ms, Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object> over)
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(ms);
            timer.IsRepeating = false;
            timer.Tick += over; // a named method, let go of in Close: a timer and a page that hold each other are never collected
            return timer;
        }

        /// <summary>The first page: at <paramref name="at"/>, or where Settings was last.</summary>
        internal void Start(Func<IReadOnlyList<SettingsView.Category>> build, SettingsView.Position? at)
        {
            _build = build;
            _category = at?.Id ?? _lastCategory;
            ReadCategories();
            Show();
            if (at?.Row is { } row) FindRow(row);
        }

        public event Action? WindowClosed;

        /// <summary>The window goes for good.</summary>
        internal void Close()
        {
            if (_closed) return;
            _lastCategory = _category;
            CloseOver(0);
            _closed = true;
            _searchSoon.Stop();
            _searchSoon.Tick -= OnSearchSoon;
            _noticeOver.Stop();
            _noticeOver.Tick -= OnNoticeOver;
            _dialog?.Hide();
            Clear();
            _list.Items.Clear();
            WindowClosed?.Invoke();
        }

        // ── Categories and pages ────────────────────────────────────────

        private SettingsView.Category? Current => _categories.FirstOrDefault(c => c.Id == _category);

        private void ReadCategories()
        {
            _categories = _build().Where(c => c.HasContent).ToArray();
            if (Current == null)
            {
                CloseOver(0);
                _category = _categories.FirstOrDefault()?.Id;
            }
            _filling = true;
            try
            {
                if (_list.Items.Count != _categories.Count || _categories.Where((c, i) => (_list.Items[i] as ListViewItem)?.Tag as string != c.Id).Any())
                {
                    _list.Items.Clear();
                    foreach (var category in _categories)
                    {
                        var item = new ListViewItem
                        {
                            Tag = category.Id, MinHeight = 36, Padding = new Thickness(12, 0, 12, 0),
                            Content = new TextBlock { Text = category.Name, FontSize = TypeRamp.BodySmall, TextTrimming = TextTrimming.CharacterEllipsis },
                        };
                        AutomationProperties.SetName(item, category.Name);
                        _list.Items.Add(item);
                    }
                }
                PointAtCategory();
            }
            finally { _filling = false; }
            if (_pages.Count == 0 && Current is { } current) _pages.Add(PageOf(current));
        }

        private void PointAtCategory()
        {
            bool filling = _filling;
            _filling = true;
            _list.SelectedItem = _list.Items.FirstOrDefault(item => (item as ListViewItem)?.Tag as string == _category);
            _filling = filling;
        }

        /// <summary>A category's page. Its panel only stands for it, for those who ask which page shows: the rows are the category's.</summary>
        private static Page PageOf(SettingsView.Category category) => new(new PadPanel(PanelSide.Full, "", category.Name, settingsRows: true), category.Name, null, null);

        private void OnCategory(object sender, SelectionChangedEventArgs e)
        {
            if (!_filling && !_closed && (_list.SelectedItem as ListViewItem)?.Tag is string id) GoToCategory(id);
        }

        private void GoToCategory(string id)
        {
            if (_search.Text.Length > 0)
            {
                _filling = true; // the search's own change is not waited for
                _search.Text = "";
                _filling = false;
            }
            Enter(id);
            CloseOver(1);
            Show();
        }

        /// <summary>The category pages open from now on, without drawing it (a row found by the search is in another one).</summary>
        private void Enter(string id)
        {
            if (id == _category || _categories.FirstOrDefault(c => c.Id == id) is not { } category) return;
            CloseOver(0);
            _category = id;
            _pages.Add(PageOf(category));
            PointAtCategory();
        }

        /// <summary>Closes the pages over the first <paramref name="kept"/>, the top one first.</summary>
        private void CloseOver(int kept)
        {
            while (_pages.Count > kept)
            {
                var page = _pages[^1];
                _pages.RemoveAt(_pages.Count - 1);
                page.Panel.List.Updated -= OnPanelRows;
                if (!_panels.Children.Remove(page.Panel)) continue; // a category's
                page.Panel.Hide();
            }
        }

        private bool Searching => _pages.Count == 1 && _search.Text.Trim().Length > 0;

        private void Show(bool keepPlace = false)
        {
            if (_closed || _pages.Count == 0) return;
            var page = _pages[^1];
            _title.Text = Searching ? L10n.Get("Search") : page.Name;
            _detail.Text = Searching ? "" : page.Detail ?? "";
            _detail.Visibility = _detail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _back.Visibility = _pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            Draw(Lines(), keepPlace);
            if (_pages.Count == 1 && !Searching) Current?.Opened?.Invoke();
        }

        // ── ISettingsView ───────────────────────────────────────────────

        PadPanel ISettingsView.ActivePage => _pages[^1].Panel;

        bool ISettingsView.IsHub => false;

        SettingsView.Position ISettingsView.Where() => Place(null);

        private SettingsView.Position Place(string? row) => new(_category, row, true, new Dictionary<string, string>());

        void ISettingsView.Push(PadPanel panel, string name, string? detail, bool wide)
        {
            if (_closed) return;
            _pages.Add(new Page(panel, name.Length > 0 ? name : panel.Title, detail, _pressed));
            _pressed = null;
            _panels.Children.Add(panel);
            panel.List.Updated += OnPanelRows;
            Show();
            _back.Focus(FocusState.Programmatic);
        }

        void ISettingsView.Back() => GoBack();

        private void GoBack()
        {
            if (_closed || _pages.Count <= 1) return;
            string? from = _pages[^1].OpenedBy;
            CloseOver(_pages.Count - 1);
            Show();
            if (from != null) FindRow(from);
        }

        private void OnBack(object sender, RoutedEventArgs e) => (_pages[^1].Panel.Back ?? GoBack)();

        void ISettingsView.Refresh() => Refresh();

        void ISettingsView.Rebuild()
        {
            _rebuildDue = true;
            DrawSoon();
        }

        void ISettingsWindow.ToTop()
        {
            if (_closed || _pages.Count <= 1) return;
            CloseOver(1);
            Show();
        }

        void ISettingsWindow.GoTo(SettingsView.Position place) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            if (place.Id != null) GoToCategory(place.Id);
            if (place.Row != null) FindRow(place.Row);
        });

        // ── Drawing again ───────────────────────────────────────────────

        /// <summary>The page on top has other rows, or the same with other values.</summary>
        private void OnPanelRows()
        {
            if (_closed || _pages.Count <= 1) return;
            if (_pages[^1].Panel.List.Items.SequenceEqual(_drawn.Select(line => line.Row))) Update();
            else
            {
                _drawDue = true;
                DrawSoon();
            }
        }

        /// <summary>
        /// After the press that asked for it, and once however many ask: the control pressed is still at work, and is one of
        /// those that go.
        /// </summary>
        private void DrawSoon()
        {
            if (_queued || _held > 0 || _closed) return;
            _queued = DispatcherQueue.TryEnqueue(() =>
            {
                _queued = false;
                if (_closed || _held > 0) return;
                bool rebuild = _rebuildDue;
                _rebuildDue = _drawDue = false;
                if (rebuild) ReadCategories();
                Show(keepPlace: true);
            });
        }

        private void Hold() => _held++;

        private void LetGo()
        {
            if (_held > 0) _held--;
            if (_held == 0 && (_rebuildDue || _drawDue)) DrawSoon();
        }

        private void Refresh()
        {
            if (_closed || _pages.Count == 0) return;
            if (_pages.Count > 1) _pages[^1].Panel.List.RefreshValues(); // tells OnPanelRows
            else Update();
        }

        // ── Search and keys ─────────────────────────────────────────────

        private void OnSearch(object sender, TextChangedEventArgs e)
        {
            if (_filling || _closed) return;
            _searchSoon.Stop();
            _searchSoon.Start();
        }

        private void OnSearchSoon(DispatcherQueueTimer timer, object args)
        {
            if (_closed) return;
            CloseOver(1);
            Show();
        }

        private void OnPreviewKey(object sender, KeyRoutedEventArgs e)
        {
            // A controller moves nothing in the window: Windows hands its buttons to XAML as keys of their own.
            if (e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft) { e.Handled = true; return; }
            if (_dialog != null) return; // the open question's keys (Esc says no), not the page's behind it
            bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
            if (e.Key == VirtualKey.F && Down(VirtualKey.Control))
            {
                e.Handled = true;
                _search.Focus(FocusState.Keyboard);
                _search.SelectAll();
            }
            else if (e.Key == VirtualKey.Left && Down(VirtualKey.Menu) || e.Key == VirtualKey.Escape && _held == 0)
            {
                if (_pages.Count > 1) OnBack(sender, e);
                else if (_search.Text.Length > 0) _search.Text = "";
                else return;
                e.Handled = true;
            }
        }

        /// <summary>The mouse's own Back button.</summary>
        private void OnPointer(object sender, PointerRoutedEventArgs e)
        {
            if (_pages.Count <= 1 || !e.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
            e.Handled = true;
            OnBack(sender, e);
        }

        // ── Notices, questions and typing ───────────────────────────────

        void ISettingsWindow.Say(string text, NoticeKind kind) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || string.IsNullOrWhiteSpace(text)) return;
            _notice.Severity = kind == NoticeKind.Error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
            _notice.Message = text;
            _notice.IsOpen = true;
            _noticeOver.Stop();
            _noticeOver.Interval = NoticeRules.Duration(kind, text);
            _noticeOver.Start();
        });

        void ISettingsWindow.HideNotice() => DispatcherQueue.TryEnqueue(() => { if (!_closed) _notice.IsOpen = false; });

        private void OnNoticeOver(DispatcherQueueTimer timer, object args) => _notice.IsOpen = false;

        /// <summary>One dialog at a time: XAML refuses a second.</summary>
        private readonly SemaphoreSlim _dialogs = new(1, 1);
        private ContentDialog? _dialog;

        private async Task<ContentDialogResult> ShowDialog(ContentDialog dialog)
        {
            await _dialogs.WaitAsync();
            try
            {
                if (_closed || XamlRoot == null) return ContentDialogResult.None;
                dialog.XamlRoot = XamlRoot;
                _dialog = dialog;
                var answer = await dialog.ShowAsync();
                return _closed ? ContentDialogResult.None : answer;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Window] a question of Settings couldn't be asked: {ex.Message}");
                return ContentDialogResult.None;
            }
            finally
            {
                _dialog = null;
                _dialogs.Release();
            }
        }

        async void ISettingsWindow.Ask(string title, string question, string yes, string no, Action then, (string Label, Action Run)? other)
        {
            _pressed = null; // what the answer opens, no row did
            var dialog = new ContentDialog
            {
                RequestedTheme = ElementTheme.Dark, Title = title, Content = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = yes, SecondaryButtonText = other?.Label ?? "", CloseButtonText = no, DefaultButton = ContentDialogButton.Close,
            };
            var answer = await ShowDialog(dialog);
            if (answer == ContentDialogResult.None) return;
            if (answer == ContentDialogResult.Secondary) other?.Run();
            else then();
            Refresh();
        }

        async void ISettingsWindow.Type(string title, string hint, string? current, Func<string?, Task<bool>> save, bool multiline)
        {
            _pressed = null;
            var box = new TextBox { Text = current ?? "", PlaceholderText = hint, IsSpellCheckEnabled = false, MinWidth = 380 };
            if (multiline)
            {
                box.AcceptsReturn = true;
                box.TextWrapping = TextWrapping.Wrap;
                box.Height = 200;
                box.MaxLength = 4000;
                ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            }
            box.Loaded += (_, _) => box.SelectAll();
            var refused = new TextBlock
            {
                Text = L10n.Get("WindowsCouldntSaveTheKey"), Foreground = Palette.Paint(Palette.DangerText), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            };
            var dialog = new ContentDialog
            {
                RequestedTheme = ElementTheme.Dark, Title = title, Content = new StackPanel { Spacing = 8, Children = { box, refused } },
                PrimaryButtonText = L10n.Get("Save"), CloseButtonText = L10n.Get("Cancel"), DefaultButton = multiline ? ContentDialogButton.None : ContentDialogButton.Primary,
            };
            dialog.PrimaryButtonClick += async (_, e) =>
            {
                var wait = e.GetDeferral();
                dialog.IsPrimaryButtonEnabled = false; // Windows may take its time over a key
                try
                {
                    string typed = multiline ? box.Text.Replace("\r\n", "\n").Replace('\r', '\n') : box.Text;
                    if (await save(SettingsStore.Clean(typed))) return;
                    refused.Visibility = Visibility.Visible;
                    e.Cancel = true;
                }
                finally
                {
                    dialog.IsPrimaryButtonEnabled = true;
                    wait.Complete();
                }
            };
            if (await ShowDialog(dialog) != ContentDialogResult.Primary) return;
            ((ISettingsWindow)this).Say(L10n.Get("Saved"), NoticeKind.Info);
            Refresh();
        }
    }
}
