using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.System;

namespace Scarlett.Pages
{
    /// <summary>A line on the window's left: a section (one of the Library's collections, Suspended or Downloads) with how many it lists, or a heading over them.</summary>
    public sealed class WindowSection : INotifyPropertyChanged
    {
        private string _count = "";

        /// <summary>Empty for a heading.</summary>
        public required string Id { get; init; }
        public required string Name { get; init; }
        public string Count
        {
            get => _count;
            set
            {
                if (_count == value) return;
                _count = value;
                PropertyChanged?.Invoke(this, new(nameof(Count)));
            }
        }
        public bool IsHeading => Id.Length == 0;
        public Visibility HeadingShown => IsHeading ? Visibility.Visible : Visibility.Collapsed;
        public Visibility LineShown => IsHeading ? Visibility.Collapsed : Visibility.Visible;
        /// <summary>New messages are something to look at; every other number only says how many there are.</summary>
        public Brush CountInk => Theming.Palette.Paint(Id == WindowSections.Friends ? Theming.Palette.Accent : Theming.Palette.TextTertiary);
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>A game in the window's list or among its covers.</summary>
    public sealed class WindowGame
    {
        public required string Key { get; init; }
        public required string Name { get; init; }
        public required string Store { get; init; }
        public required string Played { get; init; }
        public required string Last { get; init; }
        /// <summary>Running or suspended, beside its name; empty otherwise.</summary>
        public string State { get; init; } = "";
        /// <summary>The mark under its name or on its cover: only while it has something to say.</summary>
        public Visibility Marked => State.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public required double Opacity { get; init; }
        /// <summary>The library's title or game it stands for.</summary>
        internal object Tag { get; init; } = null!;
        internal Func<Task<string?>>? Art { get; init; }
        internal WindowLine Line { get; init; }
    }

    /// <summary>
    /// Scarlett in a window: the Library's collections on the left and the games of the picked one, as a list sorted by its
    /// columns or as covers (or the Store and Game Pass, WindowPage.Store.cs, the downloads, WindowPage.Downloads.cs, or friends, WindowPage.Friends.cs), on the same feeds and collections as full screen's Library. A double click or Enter plays a game.
    /// Made when the window is first shown and closed for good (<see cref="Close"/>) on the way back to full screen, so
    /// someone who never uses it pays nothing.
    /// </summary>
    public sealed partial class WindowPage : UserControl
    {
        private const int ListArtWidth = 58, CoverArtWidth = 280;

        // Kept from one time to the next while Scarlett runs.
        private static string? _lastSection;
        /// <summary>The list of games is what shows, not one of the window's other pages. Set by <see cref="FillGames"/>.</summary>
        private bool _listShows;
        private static (WindowColumn Column, bool Descending)? _sort;

        private readonly ShellSession _session;
        private readonly Action<string?> _fullScreen;
        private readonly Action<Action<ShellPage>> _openThere;
        private readonly Action _freeSpace;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchSoon;
        private string? _section;
        private GameSource? _store;
        private List<GameSource?> _stores = new();
        private List<WindowSection> _sections = new();
        private bool _filling, _closed, _queued;
        private AppWindow? _window;

        internal WindowPage(ShellSession session, Action<string?> fullScreen, Action<Action<ShellPage>> openThere, Action freeSpace)
        {
            _session = session;
            _fullScreen = fullScreen;
            _openThere = openThere;
            _freeSpace = freeSpace;
            InitializeComponent();
            _sort ??= WindowLibrary.From(LibraryViewModel.SortNamed(SettingsStore.Data.LibrarySort));

            SearchBox.PlaceholderText = L10n.Get("SearchLibrary");
            FullScreenText.Text = L10n.Get("WindowFullScreen");
            SettingsText.Text = L10n.Get("Settings");
            ListButton.Content = L10n.Get("WindowList");
            CoversButton.Content = L10n.Get("WindowCovers");
            _searchSoon = DispatcherQueue.CreateTimer();
            _searchSoon.Interval = TimeSpan.FromMilliseconds(120);
            _searchSoon.IsRepeating = false;
            _searchSoon.Tick += OnSearchSoon;

            // A controller moves nothing in the window: Windows hands its buttons to XAML as keys of their own.
            AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKey), true);
            LibraryService.Changed += LibraryChanged;
            PlayStats.Changed += LibraryChanged;
            _session.LibraryFeed.OwnedChanged += LibraryChanged;
            _session.Plugins.CollectionsChanged += LibraryChanged;
            Loaded += (_, _) => { GamesView.Focus(FocusState.Programmatic); LookAtConsoles(); };
            SizeChanged += (_, _) => { LayOutTitleBar(); ShowDetails(); };
            Middle.SizeChanged += (_, _) => LayOutShelves();
            _section = _lastSection;
            ShowCovers(SettingsStore.Data.WindowCovers);
            StartGameParts();
            StartDownloads();
            StartStore();
            StartFriends();
            Fill();
        }

        private void OnSearchSoon(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object args) => SearchGames();

        /// <summary>The page goes for good: everything outside it that would keep it is let go of, and its pictures.</summary>
        internal void Close()
        {
            if (_closed) return;
            _closed = true;
            // A timer and a page that hold each other are never collected: its Tick is let go of, not only stopped.
            _searchSoon.Stop();
            _searchSoon.Tick -= OnSearchSoon;
            StopGameParts();
            StopDownloads();
            StopStore();
            StopFriends();
            LibraryService.Changed -= LibraryChanged;
            PlayStats.Changed -= LibraryChanged;
            _session.LibraryFeed.OwnedChanged -= LibraryChanged;
            _session.Plugins.CollectionsChanged -= LibraryChanged;
            _question?.Hide();
            GamesList.ItemsSource = GamesCovers.ItemsSource = null;
            SharedImages.Clear();
        }

        private ListViewBase GamesView => SettingsStore.Data.WindowCovers ? GamesCovers : GamesList;

        // ── What it shows ───────────────────────────────────────────────

        /// <summary>The library or time played changed, on any thread: drawn again once, however many changes come together.</summary>
        private void LibraryChanged() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_queued || _closed) return;
            _queued = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _queued = false;
                if (!_closed) Fill();
            });
        });

        private IReadOnlyList<HostApi.Contribution<LibraryCollection, LibraryRailContext>> Collections() =>
            _session.Contributions.Visible(ShellContributions.LibraryCollections, new LibraryRailContext(LibraryService.Hidden.Count));

        private void Fill()
        {
            _filling = true;
            try
            {
                var collections = Collections();
                int suspended = SuspendedGames().Count;
                _sections = WindowSections.Lines(collections.Select(c => c.Id), suspended > 0, !SettingsStore.Data.HideStore, !SettingsStore.Data.HideGamePass, !SettingsStore.Data.HideFriends).Select(line => line switch
                {
                    { Heading: { } heading } => new WindowSection { Id = "", Name = L10n.Get(heading) },
                    { Id: WindowSections.Suspended } => new WindowSection { Id = line.Id, Name = L10n.Get("Suspended"), Count = suspended.ToString() },
                    { Id: WindowSections.Store } => new WindowSection { Id = line.Id, Name = L10n.Get("Store") },
                    { Id: WindowSections.GamePass } => new WindowSection { Id = line.Id, Name = L10n.Get("GamePass") },
                    { Id: WindowSections.Friends } => new WindowSection { Id = line.Id, Name = L10n.Get("Friends"), Count = NewMessages() },
                    { Id: LibraryViewModel.Downloads } => new WindowSection { Id = line.Id, Name = L10n.Get("Downloads"), Count = ActiveDownloads() },
                    _ => Section(collections.First(c => c.Id == line.Id)),
                }).ToList();
                if (_section is not { Length: > 0 } || _sections.All(s => s.Id != _section)) _section = _sections.FirstOrDefault(s => !s.IsHeading)?.Id;
                Sections.ItemsSource = _sections;
                Sections.SelectedItem = _sections.FirstOrDefault(s => s.Id == _section);

                var entries = _session.LibraryFeed.Entries;
                _stores = new List<GameSource?> { null };
                foreach (var source in Enum.GetValues<GameSource>())
                    if (source != GameSource.Emulated && entries.Any(e => e.Sources.Contains(source))) _stores.Add(source);
                if (!_stores.Contains(_store)) _store = null;
                Stores.ItemsSource = _stores.Select(s => s is { } store ? UnifiedStore.StoreName(store) : L10n.Get("AllStores")).ToList();
                Stores.SelectedIndex = _stores.IndexOf(_store);
            }
            finally { _filling = false; }
            FillGames();
        }

        private static WindowSection Section(HostApi.Contribution<LibraryCollection, LibraryRailContext> collection) => new()
        {
            Id = collection.Id, Name = collection.Value.Label(), Count = Safely(collection, () => collection.Value.Count(), 0).ToString(),
        };

        /// <summary>The games Quick Resume has suspended, by Home's rule.</summary>
        private static List<Game> SuspendedGames() => HomeFeed.QuickResumeGames().Where(game => HomeFeed.RunState(game) == GameRunState.Suspended).ToList();

        private static T Safely<T>(HostApi.Contribution<LibraryCollection, LibraryRailContext> collection, Func<T> read, T otherwise)
        {
            try { return read(); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Window] {collection.Owner}'s collection {collection.Id} failed: {ex.Message}");
                return otherwise;
            }
        }

        private void FillGames()
        {
            if (_closed) return;
            _listShows = false;
            // The page that is left first puts back what it took the place of.
            if (!OnDownloads) ShowDownloads();
            if (!OnStores) ShowStorePage();
            if (!OnFriends) ShowFriends();
            if (ShowStorePage() || ShowDownloads() || ShowFriends()) return;
            var collection = Collections().FirstOrDefault(c => c.Id == _section);
            if (collection == null && _section != WindowSections.Suspended) return;
            _lastSection = _section;
            _listShows = true;
            bool sorted = collection?.Value.Sorted == true;
            var (column, descending) = _sort!.Value;
            string search = SearchBox.Text.Trim();
            IEnumerable<object> tags = collection == null
                ? SuspendedGames().Where(game => LibraryCatalog.MatchesSearch(game.Name, search))
                : (Safely(collection, () => collection.Value.List(new LibraryQuery(search, LibrarySort.Alphabetical, sorted ? _store : null)), null)?.Tiles ?? []).Select(tile => tile.Tag);
            var games = WindowLibrary.Sort(tags.Select(tag => Game(tag)).OfType<WindowGame>(), game => game.Line, column, descending);

            // Only the view that was last filled has a pick, so it goes along from the list to the covers and back.
            string? picked = ((GamesList.SelectedItem ?? GamesCovers.SelectedItem) as WindowGame)?.Key;
            var view = GamesView;
            (ReferenceEquals(view, GamesList) ? (ListViewBase)GamesCovers : GamesList).ItemsSource = null;
            view.ItemsSource = games;
            if (games.FirstOrDefault(g => g.Key == picked) is { } again) view.SelectedItem = again;
            ShowDetails();
            Heading.Text = collection?.Value.Label() ?? L10n.Get("Suspended");
            Stores.Visibility = sorted ? Visibility.Visible : Visibility.Collapsed;
            Nothing.Text = L10n.Get("NoGamesHereYet");
            Nothing.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (button, text, which) in new[] { (NameColumn, "SortByName", WindowColumn.Name), (StoreColumn, "Store", WindowColumn.Store),
                (PlayedColumn, "TimePlayed", WindowColumn.Played), (LastColumn, "LastPlayed", WindowColumn.Last) })
                button.Content = L10n.Get(text) + (which == column ? descending ? "  ▾" : "  ▴" : "");
        }

        /// <summary>A tile of a collection as a line; null for its Add and remote play tiles, which full screen has.</summary>
        private static WindowGame? Game(object tag)
        {
            var entry = tag as LibraryEntry;
            if ((tag as Game ?? entry?.Primary) is { } game)
            {
                bool stats = !SettingsStore.Data.HidePlayStats;
                string store = entry != null && !entry.Emulated ? string.Join(", ", entry.Games.Select(L10n.SourceLabel).Distinct()) : L10n.SourceLabel(game);
                return new WindowGame
                {
                    Key = LibraryViewModel.TileKey(tag) ?? game.Key, Name = entry?.Name ?? game.Name, Store = store, Opacity = 1, Tag = tag,
                    State = HomeFeed.RunState(game) switch { GameRunState.Running => "● " + L10n.Get("Running"), GameRunState.Suspended => "● " + L10n.Get("Suspended"), _ => "" },
                    Played = stats ? PlayStats.Describe(game) ?? "" : "", Last = game.LastPlayed > 0 ? RelativeTime.Ago(game.LastPlayed) : "",
                    Art = () => LibraryFeed.TileArtAsync(game),
                    Line = new WindowLine(entry?.Name ?? game.Name, store, stats ? PlayStats.SecondsPlayed(game) ?? 0 : 0, game.LastPlayed, true),
                };
            }
            if (entry is { OnConsoleOnly: true, OnConsole: { } console })
            {
                string xbox = UnifiedStore.StoreName(GameSource.Xbox), id = console.Item.Id.Length > 0 ? console.Item.Id : UnifiedStore.Key(console.Item.Title);
                return new WindowGame
                {
                    Key = entry.Key, Name = entry.Name, Store = xbox, Played = "", Last = L10n.Format("OnConsole0", console.Where), Opacity = 1, Tag = entry,
                    Art = () => ArtworkService.StoreArtAsync(console.Item.CoverUrl, entry.MatchName, ArtKind.Cover, $"store_{console.Item.Source}_{id}_cover"),
                    Line = new WindowLine(entry.Name, xbox, 0, 0, false),
                };
            }
            if (entry?.Owned.FirstOrDefault() is not { } owned) return null;
            string from = string.Join(", ", entry.Owned.Select(o => UnifiedStore.StoreName(o.Source)).Distinct());
            return new WindowGame
            {
                Key = entry.Key, Name = entry.Name, Store = from, Played = "", Last = L10n.Get(entry.Owned.Any(EpicHandovers.EpicInstalls) ? "DownloadBadgeInstalling" : "NotInstalled"), Opacity = 0.6, Tag = entry,
                Art = () => ArtworkService.StoreArtAsync(owned.CoverUrl, entry.MatchName, ArtKind.Cover, $"store_{owned.Source}_{owned.Id}_cover"),
                Line = new WindowLine(entry.Name, from, 0, 0, false),
            };
        }

        // ── Pictures: only for the lines on screen ──────────────────────

        private void OnListRow(ListViewBase sender, ContainerContentChangingEventArgs args) => ShowArt(args, ListArtWidth);

        private void OnCoverTile(ListViewBase sender, ContainerContentChangingEventArgs args) => ShowArt(args, CoverArtWidth);

        /// <summary>The covers share the whole width: as many beside each other as stay near a cover's usual size.</summary>
        private void OnCoversRoom(object sender, SizeChangedEventArgs e)
        {
            var covers = (GridView)sender;
            if (covers.ItemsPanelRoot is ItemsWrapGrid panel) panel.ItemWidth = WindowSections.CoverWidth(covers.ActualWidth - covers.Padding.Left - covers.Padding.Right);
        }

        private async void ShowArt(ContainerContentChangingEventArgs args, int width)
        {
            if ((args.ItemContainer.ContentTemplateRoot as FrameworkElement)?.FindName("Art") is not Image image) return;
            image.Source = null;
            image.Tag = null;
            if (args.InRecycleQueue || (args.Item switch { WindowGame g => g.Art, WindowStoreGame s => s.Art, _ => null }) is not { } art) return;
            object game = args.Item;
            image.Tag = game;
            try
            {
                var path = await art();
                // A wide picture stands whole in the cover's place.
                bool wide = path == null && game is WindowStoreGame { Wide: not null };
                if (wide && !_closed && ReferenceEquals(image.Tag, game)) path = await ((WindowStoreGame)game).Wide!();
                // The line may show another game by now, or the page be gone.
                if (path == null || _closed || !ReferenceEquals(image.Tag, game)) return;
                if (SharedImages.Get(path, width) is not { } picture)
                {
                    picture = new BitmapImage { DecodePixelWidth = width, UriSource = new Uri(path) };
                    SharedImages.Put(path, width, picture);
                }
                image.Stretch = wide ? Stretch.Uniform : Stretch.UniformToFill;
                image.Source = picture;
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] a cover failed: {ex.Message}"); }
        }

        // ── Clicks and keys ─────────────────────────────────────────────

        private void OnSection(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || Sections.SelectedItem is not WindowSection { IsHeading: false } section) return;
            _section = section.Id;
            FillGames();
            LookAtConsoles();
        }

        /// <summary>
        /// The list of games shows, as full screen's Library does: the player's consoles are asked for what they have when that was a
        /// while ago. Not for the window's other pages.
        /// </summary>
        private void LookAtConsoles()
        {
            if (_listShows) XboxConsoleShelf.LookSoon();
        }

        /// <summary>A heading can't be picked, by the mouse or the arrow keys. Lines are used again for others, so both ways.</summary>
        private void OnSectionRow(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (!args.InRecycleQueue) args.ItemContainer.IsEnabled = args.Item is not WindowSection { IsHeading: true };
        }

        private void OnStore(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || Stores.SelectedIndex < 0) return;
            _store = _stores[Stores.SelectedIndex];
            FillGames();
        }

        private void OnNameColumn(object sender, RoutedEventArgs e) => SortBy(WindowColumn.Name);
        private void OnStoreColumn(object sender, RoutedEventArgs e) => SortBy(WindowColumn.Store);
        private void OnPlayedColumn(object sender, RoutedEventArgs e) => SortBy(WindowColumn.Played);
        private void OnLastColumn(object sender, RoutedEventArgs e) => SortBy(WindowColumn.Last);

        private void SortBy(WindowColumn column)
        {
            _sort = WindowLibrary.Clicked(_sort!.Value.Column, _sort.Value.Descending, column);
            FillGames();
        }

        private void OnListView(object sender, RoutedEventArgs e) => PickView(covers: false);
        private void OnCoversView(object sender, RoutedEventArgs e) => PickView(covers: true);

        private void PickView(bool covers)
        {
            if (SettingsStore.Data.WindowCovers != covers)
            {
                SettingsStore.Data.WindowCovers = covers;
                SettingsStore.Save();
            }
            ShowCovers(covers);
            FillGames();
            if (GamesView.SelectedItem is { } picked) GamesView.ScrollIntoView(picked);
        }

        private void ShowCovers(bool covers)
        {
            ListButton.IsChecked = !covers;
            CoversButton.IsChecked = covers;
            GamesCovers.Visibility = covers ? Visibility.Visible : Visibility.Collapsed;
            GamesList.Visibility = Columns.Visibility = covers ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnSearch(object sender, TextChangedEventArgs e)
        {
            _searchSoon.Stop();
            _searchSoon.Start();
        }

        /// <summary>Esc empties the search and goes back to the games; Down and Enter go to them.</summary>
        private void OnSearchKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key is not (VirtualKey.Escape or VirtualKey.Down or VirtualKey.Enter)) return;
            e.Handled = true;
            if (e.Key == VirtualKey.Escape) SearchBox.Text = "";
            if (OnFriends)
            {
                FriendsList.SelectedItem ??= FirstFriend();
                (FriendsList.ContainerFromItem(FriendsList.SelectedItem) as Control ?? FriendsList).Focus(FocusState.Keyboard);
                return;
            }
            ListViewBase games = OnStores ? StoreGames : GamesView;
            if (games.SelectedItem == null && games.Items.Count > 0) games.SelectedIndex = 0;
            games.Focus(FocusState.Keyboard);
        }

        private void OnPreviewKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key is >= VirtualKey.GamepadA and <= VirtualKey.GamepadRightThumbstickLeft) { e.Handled = true; return; }
            if (_question != null) return; // the open question's keys, not the page's behind it
            if (e.Key != VirtualKey.F && e.Key != Comma
                || !InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
            e.Handled = true;
            if (e.Key == Comma) { WindowMode.OpenSettings?.Invoke(null); return; }
            SearchBox.Focus(FocusState.Keyboard);
            SearchBox.SelectAll();
        }

        private void OnGamesKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || GamesView.SelectedItem is not WindowGame game) return;
            e.Handled = true;
            PlayOrOpen(game);
        }

        private void OnOpen(object sender, DoubleTappedRoutedEventArgs e)
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is WindowGame game) PlayOrOpen(game);
        }

        /// <summary>The game's page, which full screen has.</summary>
        private void Open(WindowGame game) => _openThere(shell =>
        {
            IShellHost host = shell;
            if (game.Tag is LibraryEntry entry) host.OpenEntry(entry);
            else if (game.Tag is Game only) host.OpenGame(only);
        });

        private void OnFullScreen(object sender, RoutedEventArgs e) => _fullScreen(null);

        /// <summary>Settings, in a window of its own; Ctrl+, too.</summary>
        private void OnSettings(object sender, RoutedEventArgs e) => WindowMode.OpenSettings?.Invoke(null);

        private const VirtualKey Comma = (VirtualKey)0xBC;

        // ── The title bar ───────────────────────────────────────────────

        internal void WatchTitleBar(AppWindow window)
        {
            _window = window;
            LayOutTitleBar();
        }

        /// <summary>Room for Windows' own three buttons, and the search box and the button left clickable in a bar that moves the window.</summary>
        private void LayOutTitleBar() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed || _window is not { } window || XamlRoot is not { } root) return;
            try
            {
                double scale = root.RasterizationScale;
                CaptionButtons.Width = new GridLength(Math.Max(0, window.TitleBar.RightInset / scale));
                Bar.UpdateLayout();
                RectInt32 On(FrameworkElement element)
                {
                    var r = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
                    return new RectInt32((int)(r.X * scale), (int)(r.Y * scale), (int)(r.Width * scale), (int)(r.Height * scale));
                }
                InputNonClientPointerSource.GetForWindowId(window.Id).SetRegionRects(NonClientRegionKind.Passthrough, [On(SearchBox), On(FullScreenButton)]);
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] title bar: {ex.Message}"); }
        });

        // ── Questions ───────────────────────────────────────────────────

        private ContentDialog? _question;
        private bool? _answer;

        internal bool Asking => _question != null;

        /// <summary>The controller's answer to the question that is open: A yes, B no.</summary>
        internal void Answer(bool yes)
        {
            _answer = yes;
            _question?.Hide();
        }

        internal async void Ask(string title, string text, string yes, string no, Action then, Action? otherwise = null)
        {
            if (_question != null || _closed || XamlRoot == null) return;
            _answer = null;
            var dialog = _question = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ElementTheme.Dark, Title = title, Content = text.Length > 0 ? new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } : null,
                PrimaryButtonText = yes, CloseButtonText = no, DefaultButton = ContentDialogButton.Primary,
            };
            bool agreed = false;
            try
            {
                var result = await dialog.ShowAsync();
                agreed = _answer ?? result == ContentDialogResult.Primary;
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] a question couldn't be asked: {ex.Message}"); }
            finally { _question = null; }
            if (_closed) return;
            if (agreed) then();
            else otherwise?.Invoke();
        }
    }
}
