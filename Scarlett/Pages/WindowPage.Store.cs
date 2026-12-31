using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;

namespace Scarlett.Pages
{
    /// <summary>A game of the Store or Game Pass among the window's covers. What is under its cover follows prices and downloads.</summary>
    public sealed class WindowStoreGame : INotifyPropertyChanged
    {
        public required string Key { get; init; }
        public required string Name { get; init; }
        /// <summary>A discount on its cover ("−50%"); empty for none.</summary>
        public string Mark { get; private set; } = "";
        /// <summary>The price before the discount, struck out; empty for none.</summary>
        public string Before { get; private set; } = "";
        /// <summary>Its price, or that you have it, or how far its download is.</summary>
        public string Line { get; private set; } = "";
        public Visibility MarkShown => Mark.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility BeforeShown => Before.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>The Store's game, or null for one of Game Pass's until it is picked.</summary>
        internal StoreGame? Game { get; init; }
        internal StoreItem? Item { get; init; }
        internal Func<Task<string?>>? Art { get; init; }
        /// <summary>Its wide picture, for a game without a cover: Steam's newest often have only that.</summary>
        internal Func<Task<string?>>? Wide { get; init; }
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Say(string mark, string before, string line)
        {
            if (mark == Mark && before == Before && line == Line) return;
            (Mark, Before, Line) = (mark, before, line);
            foreach (var name in new[] { nameof(Mark), nameof(MarkShown), nameof(Before), nameof(BeforeShown), nameof(Line) }) PropertyChanged?.Invoke(this, new(name));
        }

        /// <summary>What a screen reader calls it.</summary>
        public override string ToString() => string.Join(", ", new[] { Name, Mark, Line }.Where(text => text.Length > 0));
    }

    /// <summary>One way to have the picked game: a store and its price there.</summary>
    public sealed class WindowOffer
    {
        public required string Store { get; init; }
        public required string Price { get; init; }
        internal GameCopy Copy { get; init; } = null!;
        public override string ToString() => $"{Store}, {Price}";
    }

    // The window's Store and Game Pass, in place of the games: full screen's shelves (the same feeds, shelves and prices) one at
    // a time, with the picked game and every store's price on the right. The search box looks through the page that shows.
    // Buying is the store's own checkout; a double click never buys or installs.
    public sealed partial class WindowPage
    {
        // Kept from one time to the next while Scarlett runs.
        private static string? _storeShelf, _passShelf;

        private const int StoreArtWidth = 560, PricePauseMs = 400, ShelvesInARow = 8, NarrowMiddle = 520;

        private StoreViewModel? _storeModel;
        private GamePassViewModel? _passModel;
        private GamePassInputs? _passFrom;
        private int _passPlans;
        private readonly HashSet<StoreGame> _asked = new();
        private bool _asking, _fillingStore;
        /// <summary>The section the page is laid out for now; null while it isn't shown.</summary>
        private string? _storeShown;
        private string _shelvesShown = "", _shelfPickShown = "";
        private List<WindowStoreGame> _storeGames = new();
        private ScrollViewer? _storeScroll;
        private IDisposable? _settingsWatch;

        // The picked game.
        private StoreGame? _product;
        private string? _productArt;
        /// <summary>The store picked by hand among the picked game's; null keeps to the first.</summary>
        private (GameSource Source, CopyState State)? _offer;

        private bool OnGamePass => _section == WindowSections.GamePass;
        private bool OnStores => OnGamePass || _section == WindowSections.Store;

        private void StartStore()
        {
            _session.StoreFeed.Changed += StoreChanged;
            _session.StoreFeed.PricesChanged += StorePricesChanged;
            _session.GamePassFeed.Changed += StoreChanged;
            _session.GamePassFeed.BadgesChanged += StorePricesChanged;
            // A page switched off in Settings goes from the left, and comes back.
            _settingsWatch = HostEvents.Bus.Subscribe<SettingChanged>(changed =>
            {
                if (changed.Setting is nameof(ScarlettSettingsData.HideStore) or nameof(ScarlettSettingsData.HideGamePass)) LibraryChanged();
            });
            StorePageButton.Content = L10n.Get("GamePage");
        }

        private void StopStore()
        {
            _session.StoreFeed.Changed -= StoreChanged;
            _session.StoreFeed.PricesChanged -= StorePricesChanged;
            _session.GamePassFeed.Changed -= StoreChanged;
            _session.GamePassFeed.BadgesChanged -= StorePricesChanged;
            _settingsWatch?.Dispose();
            if (_storeModel != null) { _storeModel.ResultsChanged -= SearchedStore; _storeModel.StatusChanged -= SearchedStore; }
            if (_storeScroll != null) _storeScroll.ViewChanged -= OnStoreScrolled;
            StoreGames.ItemsSource = StoreOffers.ItemsSource = null;
            Shelves.Children.Clear();
            StoreLoading.IsActive = false;
        }

        // ── Showing it ──────────────────────────────────────────────────

        /// <summary>Shows the Store or Game Pass when its section is picked, and the games again when another is. True for these two.</summary>
        private bool ShowStorePage()
        {
            if (!OnStores)
            {
                if (_storeShown == null) return false;
                _storeShown = null;
                SearchFor(null);
                StoreGames.Visibility = Shelves.Visibility = ShelfPick.Visibility = StoreDetails.Visibility = Visibility.Collapsed;
                StoreGames.ItemsSource = null;
                _storeGames = new();
                StoreLoading.IsActive = false;
                HeadingInfo.Text = "";
                Pick(null);
                ListButton.Visibility = CoversButton.Visibility = Visibility.Visible;
                ShowCovers(SettingsStore.Data.WindowCovers);
                return false;
            }
            _lastSection = _section;
            if (_storeShown != _section)
            {
                _storeShown = _section;
                GamesList.Visibility = GamesCovers.Visibility = Columns.Visibility = Stores.Visibility =
                    ListButton.Visibility = CoversButton.Visibility = Visibility.Collapsed;
                StoreGames.Visibility = Visibility.Visible;
                LayOutShelves();
                Heading.Text = L10n.Get(OnGamePass ? "GamePass" : "Store");
                StoreGames.ItemsSource = null;
                _storeGames = new();
                _shelvesShown = "";
                Pick(null);
                SearchFor(_section);
                ShowDetails();
                // Loaded once and kept; shown again after a while, they are fetched behind what shows.
                if (OnGamePass) _session.GamePassFeed.Load();
                else _session.StoreFeed.Load();
            }
            FillStore();
            return true;
        }

        /// <summary>The search box looks through what shows: emptied when that changes, and it says where it looks.</summary>
        private void SearchFor(string? page)
        {
            SearchBox.Text = "";
            SearchBox.PlaceholderText = L10n.Get(page switch { WindowSections.Store => "WindowSearchStores", WindowSections.GamePass => "SearchPCGamePass", WindowSections.Friends => "WindowSearchFriends", _ => "SearchLibrary" });
            if (_storeModel is { SearchState.Status: not StoreSearchStatus.None }) _ = _storeModel.SearchAsync("", 0);
        }

        private StoreViewModel StoreModel()
        {
            if (_storeModel != null) return _storeModel;
            var feed = _session.StoreFeed;
            _storeModel = new StoreViewModel(() => feed.Shelves, () => feed.Loading, feed.Games, UnifiedStore.SearchAsync, _ => { }, _ => { });
            _storeModel.ResultsChanged += SearchedStore;
            _storeModel.StatusChanged += SearchedStore;
            return _storeModel;
        }

        private void SearchedStore() { if (!_closed && _section == WindowSections.Store && _storeShown == _section) FillStore(); }

        /// <summary>What was typed, on the Store or Game Pass. False on another page.</summary>
        private bool SearchStorePage()
        {
            if (!OnStores) return false;
            // The Store is asked once the typing pauses; Game Pass's catalog is here already.
            if (OnGamePass) FillStore();
            else _ = StoreModel().SearchAsync(SearchBox.Text, StoreViewModel.TypingPauseMs);
            return true;
        }

        /// <summary>A catalog started or finished loading, on this page's thread.</summary>
        private void StoreChanged()
        {
            if (!_closed && _storeShown != null && _storeShown == _section) FillStore();
        }

        private void FillStore()
        {
            if (OnGamePass) FillGamePass();
            else FillShelves(_session.StoreFeed.Shelves.Select(shelf => (Id: shelf.Title, Name: UnifiedStore.ShelfLabel(shelf.Title),
                Games: (Func<List<WindowStoreGame>>)(() => shelf.Games.Where(game => game.IsGame).Select(Cover).ToList()))).ToList());
        }

        /// <summary>Game Pass's shelves, worked out away from this thread, and only when what they come from changed.</summary>
        private async void FillGamePass()
        {
            var feed = _session.GamePassFeed;
            _passModel ??= new GamePassViewModel(() => feed.Catalog, () => feed.Extras, () => feed.Lists,
                StoreCatalog.GamePassLists.Select(list => list.Title).ToArray(), () => feed.Loading, () => feed.Ready,
                () => LibraryService.Games, UnifiedStore.Key, _ => { }, _ => { });
            var model = _passModel;
            var inputs = model.Inputs(GamePassFeed.InstalledIds());
            if (feed.Ready && inputs != _passFrom)
            {
                int plan = ++_passPlans;
                try
                {
                    var shelves = await Task.Run(() => model.Plan(inputs));
                    if (_closed || plan != _passPlans) return;
                    model.Apply(shelves);
                    _passFrom = inputs;
                }
                catch (Exception ex) { DebugLogger.Log($"[Window] Game Pass's shelves failed: {ex.Message}"); }
                if (!OnGamePass || _storeShown != _section) return;
            }
            FillShelves(model.Shelves.Where(shelf => shelf.Games.Count > 0).Select(shelf => (Id: shelf.Kind + ":" + shelf.Name, Name: GamePassSurface.Label(shelf),
                Games: (Func<List<WindowStoreGame>>)(() => shelf.Games.Select(Cover).ToList()))).ToList());
        }

        private void FillShelves(List<(string Id, string Name, Func<List<WindowStoreGame>> Games)> shelves)
        {
            bool loading = OnGamePass ? _session.GamePassFeed.Loading : _session.StoreFeed.Loading;
            string search = SearchBox.Text.Trim();
            var found = OnGamePass || search.Length == 0 ? null : StoreModel().Results;
            bool searching = OnGamePass ? search.Length > 0 : found != null;

            string? kept = OnGamePass ? _passShelf : _storeShelf;
            string? picked = searching ? null : shelves.Any(shelf => shelf.Id == kept) ? kept : shelves.FirstOrDefault().Id;
            ShowShelves(shelves.Select(shelf => (shelf.Id, shelf.Name)).ToList(), picked);

            var games = OnGamePass && searching ? _passModel!.Matches(search).Select(Cover).ToList()
                : found != null ? found.Value.Results.Select(Cover).ToList()
                : picked != null ? shelves.First(shelf => shelf.Id == picked).Games() : new();
            if (!games.Select(game => game.Key).SequenceEqual(_storeGames.Select(game => game.Key))
                || !games.Select(game => game.Game).SequenceEqual(_storeGames.Select(game => game.Game)))
            {
                string? before = (StoreGames.SelectedItem as WindowStoreGame)?.Key;
                _fillingStore = true;
                _storeGames = games;
                StoreGames.ItemsSource = games;
                StoreGames.SelectedItem = games.FirstOrDefault(game => game.Key == before) ?? games.FirstOrDefault();
                _fillingStore = false;
                Pick(StoreGames.SelectedItem as WindowStoreGame);
            }
            RefreshStorePrices();

            StoreLoading.IsActive = loading && games.Count == 0 || StoreSearching;
            HeadingInfo.Text = OnGamePass ? search.Length > 0 ? L10n.Format("0ResultsFor1", games.Count, search) : "" : StoreModel().SearchState switch
            {
                { Status: StoreSearchStatus.Searching } state => L10n.Format("SearchingFor0", state.Query),
                { Status: StoreSearchStatus.Done } state => L10n.Format("0ResultsFor1", state.Found, state.Query),
                { Status: StoreSearchStatus.Failed } => L10n.Get("SearchFailedCheckYourConnection"),
                _ => "",
            };
            Nothing.Text = loading ? L10n.Get(OnGamePass ? "LoadingGamePass" : "LoadingTheStore")
                : searching ? L10n.Format("NothingFoundFor0", search)
                : L10n.Get(OnGamePass ? "CouldntLoadTheGamePassCatalog" : "CouldnTLoadTheStoreCheckConnection");
            Nothing.Visibility = games.Count == 0 && !StoreSearching ? Visibility.Visible : Visibility.Collapsed;
            AskStores();
        }

        private bool StoreSearching => !OnGamePass && _storeModel?.SearchState.Status == StoreSearchStatus.Searching && _storeGames.Count == 0;

        // ── The shelves' names ──────────────────────────────────────────

        private void ShowShelves(List<(string Id, string Name)> shelves, string? picked)
        {
            string names = string.Join('\n', shelves.Select(shelf => shelf.Id + "\t" + shelf.Name));
            if (names != _shelvesShown)
            {
                _shelvesShown = names;
                Shelves.Children.Clear();
                foreach (var (id, name) in shelves)
                {
                    var button = new ToggleButton { Content = name, Tag = id, FontSize = TypeRamp.Caption, Padding = new Thickness(12, 4, 12, 5) };
                    button.Click += OnShelf;
                    Shelves.Children.Add(button);
                }
            }
            foreach (var button in Shelves.Children.OfType<ToggleButton>()) button.IsChecked = button.Tag as string == picked;
            _fillingStore = true;
            if (names != _shelfPickShown)
            {
                _shelfPickShown = names;
                ShelfPick.ItemsSource = shelves.Select(shelf => shelf.Name).ToList();
            }
            ShelfPick.SelectedIndex = shelves.FindIndex(shelf => shelf.Id == picked);
            _fillingStore = false;
            LayOutShelves();
        }

        /// <summary>Many shelves in a narrow window: a list to pick from, where their names would take half of the page.</summary>
        private void LayOutShelves()
        {
            if (_storeShown == null) return;
            bool list = Shelves.Children.Count > ShelvesInARow && Middle.ActualWidth < NarrowMiddle;
            Shelves.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
            ShelfPick.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnShelfPick(object sender, SelectionChangedEventArgs e)
        {
            if (!_fillingStore && ShelfPick.SelectedIndex is >= 0 and int index && index < Shelves.Children.Count) ShowShelf((string)((FrameworkElement)Shelves.Children[index]).Tag);
        }

        private void OnShelf(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string id) ShowShelf(id);
        }

        private void ShowShelf(string id)
        {
            // Another shelf starts at its first game.
            if (id != (OnGamePass ? _passShelf : _storeShelf))
            {
                StoreGames.ItemsSource = null;
                _storeGames = new();
            }
            if (OnGamePass) _passShelf = id;
            else _storeShelf = id;
            // A shelf in place of what was found.
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Text = "";
                if (!OnGamePass) _ = StoreModel().SearchAsync("", 0);
            }
            FillStore();
            if (_storeGames.Count > 0) StoreGames.ScrollIntoView(_storeGames[0]);
        }

        // ── The games ───────────────────────────────────────────────────

        private static WindowStoreGame Cover(StoreGame game) => new()
        {
            Key = game.Key, Name = game.Title, Game = game,
            Art = () => ArtworkService.StoreArtAsync(game.CoverUrl ?? game.WideUrl, game.Title, ArtKind.Cover, $"store_u_{game.Key}_cover"),
            Wide = () => WideArtAsync(game),
        };

        /// <summary>The store's wide picture of a game, and no search by name for another.</summary>
        private static Task<string?> WideArtAsync(StoreGame game) =>
            ArtworkService.StoreArtAsync(game.WideUrl, "", ArtKind.Landscape, $"store_u_{game.Key}_wide");

        private static WindowStoreGame Cover(StoreItem item) => new()
        {
            Key = item.Id, Name = item.Title, Item = item,
            Art = () => ArtworkService.StoreArtAsync(item.CoverUrl, item.Title, ArtKind.Cover, $"store_{item.Source}_{item.Id}_cover"),
        };

        private void OnStoreTile(ListViewBase sender, ContainerContentChangingEventArgs args) => ShowArt(args, CoverArtWidth);

        /// <summary>Prices, downloads and what you have, on the covers that show and for the picked game. Told at every step of a download.</summary>
        private void StorePricesChanged()
        {
            if (_closed || _storeShown == null || _storeShown != _section) return;
            RefreshStorePrices();
        }

        private void RefreshStorePrices()
        {
            var installed = OnGamePass ? GamePassFeed.InstalledIds() : null;
            foreach (var cover in _storeGames)
            {
                if (cover.Game is { } game) SayPrice(cover, game);
                else if (cover.Item is { } item) cover.Say("", "", PassLine(item, installed!));
            }
            ShowProduct();
        }

        /// <summary>Under a game of the Store: that you have it, its download, or its lowest price.</summary>
        private void SayPrice(WindowStoreGame cover, StoreGame game)
        {
            var entry = _session.LibraryFeed.EntryForTitle(game.Title);
            if (entry?.Installed == true) { cover.Say("", "", L10n.Get("Installed")); return; }
            if (JobOf(game) is { } job) { cover.Say("", "", job.Badge); return; }
            if (entry?.Owned.Any(EpicHandovers.EpicInstalls) == true) { cover.Say("", "", L10n.Get("DownloadBadgeInstalling")); return; }
            if (entry?.Owned.Count > 0) { cover.Say("", "", L10n.Get(entry.FamilyOnly ? "FamilyLibrary" : "Owned")); return; }
            var price = WindowStoreRules.PriceOf(game);
            cover.Say(price.Percent is int percent ? $"−{percent}%" : "", UnifiedStore.PriceLabel(price.Regular), price.GamePass ? L10n.Get("GamePass") : UnifiedStore.PriceLabel(price.Price));
        }

        private static DownloadJob? JobOf(StoreGame game) =>
            game.Offers.Select(offer => offer.Item).OfType<StoreItem>().Select(DownloadManager.Find).FirstOrDefault(job => job is { Active: true });

        /// <summary>Under a game of Game Pass: its download, that it is installed, comes or leaves soon, or its kind.</summary>
        private string PassLine(StoreItem item, HashSet<string> installed)
        {
            if (DownloadManager.Find(item) is { Active: true } job) return job.Badge;
            if (installed.Contains(item.Id)) return L10n.Get("Installed");
            var lists = _session.GamePassFeed.Lists;
            if (lists.GetValueOrDefault("Coming soon")?.Contains(item.Id) == true) return L10n.Get("ComingSoon");
            if (lists.GetValueOrDefault("Leaving soon")?.Contains(item.Id) == true) return L10n.Get("LeavingSoon");
            return item.Categories?.FirstOrDefault() is { } kind ? UnifiedStore.ShelfLabel(kind) : "";
        }

        // ── Every store's price: asked for the picked game, then for what is on screen ──

        private void OnStoreScrolled(object? sender, ScrollViewerViewChangedEventArgs e) { if (!e.IsIntermediate) AskStores(); }

        /// <summary>The Store's games on screen. Game Pass's covers show no price, so none of them is asked about until it is picked.</summary>
        private IEnumerable<StoreGame> OnScreen()
        {
            if (OnGamePass || StoreGames.ItemsPanelRoot is not ItemsWrapGrid { FirstVisibleIndex: >= 0 } panel) return [];
            return _storeGames.Skip(panel.FirstVisibleIndex).Take(panel.LastVisibleIndex - panel.FirstVisibleIndex + 1).Select(cover => cover.Game).OfType<StoreGame>();
        }

        private async void AskStores()
        {
            if (_asking) return;
            _asking = true;
            try
            {
                // Once the covers are laid out, so that there is something on screen.
                await Task.Delay(50);
                if (_storeScroll == null && !_closed && FindScroll(StoreGames) is { } scroll)
                {
                    _storeScroll = scroll;
                    scroll.ViewChanged += OnStoreScrolled;
                }
                while (!_closed && _storeShown != null && WindowStoreRules.Next(_product, OnScreen(), _asked) is { Count: > 0 } next)
                {
                    await Task.WhenAll(next.Select(UnifiedStore.EnrichAsync));
                    if (_closed || _storeShown == null) return;
                    // What turned out to be hardware or an add-on goes from the shelves.
                    if (next.Any(game => !game.IsGame) && !OnGamePass) { _session.StoreFeed.RemoveNonGames(); FillStore(); }
                    else RefreshStorePrices();
                    await Task.Delay(PricePauseMs);
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] asking the stores failed: {ex.Message}"); }
            finally { _asking = false; }
        }

        private static ScrollViewer? FindScroll(DependencyObject under)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(under); i++)
            {
                var child = VisualTreeHelper.GetChild(under, i);
                if ((child as ScrollViewer ?? FindScroll(child)) is { } found) return found;
            }
            return null;
        }

        // ── The picked game ─────────────────────────────────────────────

        private void OnStorePicked(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingStore || _storeShown == null) return;
            Pick(StoreGames.SelectedItem as WindowStoreGame);
            ShowProduct();
            AskStores();
        }

        private StoreGame ProductOf(WindowStoreGame cover) => cover.Game ?? GamePassSurface.Product(_session.GamePassFeed, _session.StoreFeed, cover.Item!);

        private void Pick(WindowStoreGame? cover)
        {
            var product = cover == null ? null : ProductOf(cover);
            if (ReferenceEquals(product, _product)) return;
            _product = product;
            _offer = null;
            if (product == null) { StoreOffers.ItemsSource = null; StoreArt.Source = null; _productArt = null; }
        }

        private List<GameCopy> CopiesOf(StoreGame product) =>
            WindowStoreRules.Order(GamePageViewModel.CopiesOf(_session.LibraryFeed.EntryForTitle(product.Title), product), OnGamePass);

        private GameCopy? Picked(List<GameCopy> copies) => copies.FirstOrDefault(copy => (copy.Source, copy.State) == _offer) ?? copies.FirstOrDefault();

        private void ShowProduct()
        {
            StoreDetails.Visibility = _product != null && _storeShown != null ? Visibility.Visible : Visibility.Collapsed;
            if (_product is not { } product || _storeShown == null) return;
            var copies = CopiesOf(product);
            var picked = Picked(copies);
            var job = JobOf(product);
            StoreName.Text = product.Title;
            StoreFacts.Text = product.Facts?.Line() ?? "";
            StoreFacts.Visibility = StoreFacts.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            StoreStatus.Text = job != null ? job.StatusLine : picked switch
            {
                { State: CopyState.Installed } => L10n.Get("Installed"),
                { State: CopyState.Owned, Item: { } own } when EpicHandovers.EpicInstalls(own) => L10n.Get("EpicIsInstalling"),
                { State: CopyState.Owned, Item.FamilyShared: true } => L10n.Get("FamilyLibrary") + " · " + L10n.Get("NotInstalled"),
                { State: CopyState.Owned } => L10n.Get("InYourLibraryNotInstalled"),
                { State: CopyState.OnConsole } => L10n.Format("InstalledOnConsole0NotHere", picked.Console!.Everywhere),
                { State: CopyState.GamePass } => L10n.Get("IncludedWithYourGamePassMembership"),
                { State: CopyState.NotOwned } when copies.FirstOrDefault(copy => copy.State == CopyState.NotOwned && copy.Offer?.Price != null)?.Offer is { PriceText: { } lowest } offer =>
                    L10n.Format("LowestPrice0On1", UnifiedStore.PriceLabel(lowest), UnifiedStore.StoreName(offer.Source)),
                { State: CopyState.NotOwned } => L10n.Format("AvailableOn0", string.Join(", ", copies.Select(copy => UnifiedStore.StoreName(copy.Source)).Distinct())),
                _ => L10n.Get(product.Enriched || _asked.Contains(product) && !_asking ? "NotAvailableOnYourStores" : "LoadingDetails"),
            };

            // The same lines stay, so the one with the focus keeps it.
            var offers = copies.Select(copy => new WindowOffer { Store = UnifiedStore.StoreName(copy.Source), Price = PriceOf(copy), Copy = copy }).ToList();
            if (StoreOffers.ItemsSource is not List<WindowOffer> shown || !shown.Select(o => (o.Copy, o.Price)).SequenceEqual(offers.Select(o => (o.Copy, o.Price))))
            {
                _fillingStore = true;
                StoreOffers.ItemsSource = shown = offers;
                _fillingStore = false;
            }
            _fillingStore = true;
            StoreOffers.SelectedItem = shown.FirstOrDefault(offer => offer.Copy == picked);
            _fillingStore = false;

            string? get = GetLabel(picked, job);
            GetButton.Visibility = get != null ? Visibility.Visible : Visibility.Collapsed;
            Label(GetButton, get ?? "");
            StoreNote.Text = job != null || picked == null ? "" : picked.State switch
            {
                CopyState.NotOwned when picked.Offer?.Price != 0 => L10n.Get("WindowBuyNote"),
                CopyState.Owned when picked.Item is { } own && EpicHandovers.EpicInstalls(own) => "",
                CopyState.Owned or CopyState.GamePass => L10n.Get("WindowInstallNote"),
                _ => "",
            };
            StoreNote.Visibility = StoreNote.Text.Length > 0 && get != null ? Visibility.Visible : Visibility.Collapsed;
            ShowProductArt(product);
        }

        private static string PriceOf(GameCopy copy) => copy.State switch
        {
            CopyState.Installed => L10n.Get("Installed"),
            CopyState.Owned => L10n.Get(copy.Item?.FamilyShared == true ? "FamilyLibrary" : "Owned"),
            CopyState.OnConsole => L10n.Format("OnConsole0", copy.Console!.Where),
            CopyState.GamePass => L10n.Get("Included"),
            _ => UnifiedStore.PriceLabel(copy.Offer?.PriceText),
        };

        /// <summary>What the button does with the picked store's copy; null when there is nothing to do.</summary>
        private static string? GetLabel(GameCopy? copy, DownloadJob? job) => job != null ? L10n.Get("Downloads") : copy switch
        {
            { State: CopyState.Installed, Game: { } game } => L10n.Get(HomeFeed.RunState(game) switch { GameRunState.Running => "ReturnToGame", GameRunState.Suspended => "Resume", _ => "Play" }),
            { State: CopyState.Owned, Item: { } own } when EpicHandovers.EpicInstalls(own) => L10n.Get("OpenEpicLauncher"),
            { State: CopyState.Owned or CopyState.GamePass, Item: not null } => L10n.Get("Install"),
            // Announced, but not to be had yet.
            { State: CopyState.NotOwned, Offer: { Price: null, PriceText: "Free soon" } } => null,
            { State: CopyState.NotOwned, Offer: { CheckoutUri: not null } offer } => offer.Price == 0 ? L10n.Get("GetForFree")
                : L10n.Get("Buy") + (offer.PriceText != null ? " · " + UnifiedStore.PriceLabel(offer.PriceText) : ""),
            _ => null,
        };

        private async void ShowProductArt(StoreGame product)
        {
            if (_productArt == product.Key) return;
            _productArt = product.Key;
            StoreArt.Source = null;
            try
            {
                var path = await ArtworkService.StoreArtAsync(product.HeroUrl ?? product.WideUrl ?? product.CoverUrl, product.Title, ArtKind.Hero, $"store_u_{product.Key}_hero")
                    ?? await WideArtAsync(product);
                if (path == null || _closed || _productArt != product.Key) return;
                StoreArt.Source = new BitmapImage { DecodePixelWidth = StoreArtWidth, UriSource = new Uri(path) };
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] a store picture failed: {ex.Message}"); }
        }

        private void OnOffer(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingStore || StoreOffers.SelectedItem is not WindowOffer { Copy: var copy }) return;
            _offer = (copy.Source, copy.State);
            ShowProduct();
        }

        // ── Buying, installing, playing ─────────────────────────────────

        private void OnGet(object sender, RoutedEventArgs e)
        {
            if (_product is { } product) Get(product, Picked(CopiesOf(product)));
        }

        private async void Get(StoreGame product, GameCopy? copy)
        {
            try
            {
                if (JobOf(product) != null) { Sections.SelectedItem = _sections.FirstOrDefault(section => section.Id == LibraryViewModel.Downloads); return; }
                switch (copy)
                {
                    case { State: CopyState.Installed, Game: { } game }:
                        _launch?.Play(game);
                        break;
                    case { State: CopyState.Owned or CopyState.GamePass, Item: { } item }:
                        await InstallAsync(item);
                        break;
                    case { State: CopyState.NotOwned, Offer.CheckoutUri: { } checkout }:
                        // The one hand-off to a store: its own checkout, in the browser or the store's app.
                        if (ThemePreview.Holds(PreviewGate.Buy)) return;
                        string store = UnifiedStore.StoreName(copy.Source);
                        Say(L10n.Format("OpeningCheckoutOn0", store), NoticeKind.Info);
                        if (!checkout.StartsWith("http", StringComparison.OrdinalIgnoreCase)) PreloadLaunchers.PlayerOpens();
                        if (!await Launcher.LaunchUriAsync(new Uri(checkout))) Say(L10n.Format("CouldnTOpen0", store), NoticeKind.Error);
                        break;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] getting a game failed: {ex.Message}"); }
        }

        /// <summary>As full screen's Install (ShellPage.GetStoreItemAsync), which also has Epic's sign-in when that is needed first.</summary>
        private async Task InstallAsync(StoreItem item)
        {
            if (DownloadManager.Find(item) is { Active: true } || ThemePreview.Holds(PreviewGate.Install)) return;
            // One that only Epic's launcher can start is installed by it too: full screen has the page that says so.
            // Once Epic's launcher is at it, the launcher is where to look.
            if (EpicHandovers.EpicInstalls(item) && EpicHandovers.LauncherInstalled)
            {
                PreloadLaunchers.PlayerOpens();
                if (!await Launcher.LaunchUriAsync(new Uri(EpicHandovers.LauncherLink))) Say(L10n.Format("CouldnTOpen0", L10n.Get("EpicGamesLauncher")), NoticeKind.Error);
                return;
            }
            if (EpicHandovers.InstallsThroughEpic(item)) { _openThere(shell => _ = ((IShellHost)shell).GetStoreItemAsync(item)); return; }
            if (item.Source == GameSource.Epic)
            {
                bool signedIn;
                GetButton.IsEnabled = false; // looking takes a moment: not a second press meanwhile
                try { signedIn = await Legendary.IsSignedInAsync(); }
                catch { signedIn = false; }
                finally { GetButton.IsEnabled = true; }
                if (_closed) return;
                if (!signedIn) { _openThere(shell => _ = ((IShellHost)shell).GetStoreItemAsync(item)); return; }
                if (DownloadManager.Find(item) is { Active: true }) return;
            }
            DownloadManager.Start(item);
            Say(L10n.Format("Downloading0", item.Title), NoticeKind.Info);
        }

        private void OnStorePage(object sender, RoutedEventArgs e) { if (_product is { } product) OpenProduct(product); }

        /// <summary>The game's page, which full screen has.</summary>
        private void OpenProduct(StoreGame product) => _openThere(shell => ((IShellHost)shell).OpenStoreProduct(product));

        // ── Clicks and keys ─────────────────────────────────────────────

        /// <summary>A double click or Enter plays an installed game, as in the Library; any other has its page. It never buys or installs.</summary>
        private void PlayOrOpen(WindowStoreGame cover)
        {
            var product = ProductOf(cover);
            if (CopiesOf(product).FirstOrDefault() is { State: CopyState.Installed, Game: { } game }) _launch?.Play(game);
            else OpenProduct(product);
        }

        private void OnStoreOpen(object sender, DoubleTappedRoutedEventArgs e)
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is WindowStoreGame cover) PlayOrOpen(cover);
        }

        private void OnStoreKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || StoreGames.SelectedItem is not WindowStoreGame cover) return;
            e.Handled = true;
            PlayOrOpen(cover);
        }

        private void OnStoreContext(UIElement sender, ContextRequestedEventArgs e)
        {
            var cover = (e.OriginalSource as FrameworkElement)?.DataContext as WindowStoreGame
                ?? (e.OriginalSource as ContentControl)?.Content as WindowStoreGame ?? StoreGames.SelectedItem as WindowStoreGame;
            if (cover == null) return;
            e.Handled = true;
            StoreGames.SelectedItem = cover;
            var product = ProductOf(cover);
            var copies = CopiesOf(product);
            var menu = new MenuFlyout { XamlRoot = XamlRoot };
            void Add(string text, Action run)
            {
                var item = new MenuFlyoutItem { Text = text };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            if (Picked(copies) is { } first && GetLabel(first, JobOf(product)) is { } get) Add(get, () => Get(product, first));
            Add(L10n.Get("GamePage"), () => OpenProduct(product));
            var pages = copies.Select(copy => StorePage.Of(copy.Source, product.Title, copy.Game, copy.Item, copy.Offer, product.SteamAppId)).OfType<StorePageInfo>()
                .DistinctBy(page => page.Source).ToList();
            if (pages.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var page in pages) Add(StorePageOpener.Label(page), () => StorePageOpener.Open(Say, page));
            if (e.TryGetPosition(sender, out var at)) menu.ShowAt(sender, new FlyoutShowOptions { Position = at });
            else menu.ShowAt(StoreGames.ContainerFromItem(cover) as FrameworkElement ?? StoreGames);
        }
    }
}
