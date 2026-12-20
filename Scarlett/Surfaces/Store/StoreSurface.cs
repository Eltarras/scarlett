using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Layout;
using Scarlett.Layout.Rendering;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The unified Store tab: every game listed once with its lowest price (a game on sale with its discount beside
    /// it), chips that narrow it to the storefronts you pick and open each shelf's whole list or every sale at once, a
    /// featured block above the shelves (led by a store's seasonal sale while one runs), and a search box whose results
    /// appear above them as you type. A game opens its page, with every store's offer;
    /// buying is the only hand-off to a store (checkout). The view for <see cref="StoreViewModel"/>; the games come
    /// from <see cref="StoreFeed"/>.
    /// </summary>
    internal sealed class StoreSurface : ISurface, ISearchable, IShelfSurface, IOptionsSurface, IFocusSurface, ILayoutSurface
    {
        /// <summary>Its shelves and its search box above them, which always shows, as its layout names them.</summary>
        public FocusGraph Focus { get; }

        /// <summary>The regions a theme's Store layout draws itself (a list or carousel of the Store's games); null under Scarlett Default.</summary>
        private readonly DrawnRegions? _drawn;

        public RenderedLayout? Drawn => _drawn?.Layout;

        private static readonly SolidColorBrush NoRing = new(Colors.Transparent);

        private readonly IShellHost _host;
        private readonly StoreFeed _feed;
        private readonly StoreViewModel _model;
        private readonly Grid _view;
        private readonly ShelfView _shelves;
        private readonly TextBlock _title, _info;
        private readonly Border _searchFrame;
        private readonly TextBox _searchBox;
        private readonly FrontBlock _front = new("store_u");

        /// <param name="view">The tab's page (ShellPage.xaml), arranged from its layout: its header, search box and shelves below.</param>
        /// <param name="arrange">
        /// Arranges the view from the Store's layout (the start's theme's own, or Scarlett Default's <c>store.json</c>, or
        /// its last resort) with the Store's model and, when the layout reads an item's field, its games' fields; returns
        /// the drawing, whose regions the cursor moves between. Called once the model is made, before anything else uses
        /// the view's pieces.
        /// </param>
        public StoreSurface(IShellHost host, StoreFeed feed, Grid view, TextBlock title, TextBlock info, Border searchFrame,
            TextBox searchBox, ShelfView shelves, Func<SurfaceModel, Func<IItemProjection>, RenderedLayout?> arrange)
        {
            _host = host;
            _feed = feed;
            _view = view;
            _title = title;
            _info = info;
            _searchFrame = searchFrame;
            _searchBox = searchBox;
            _shelves = shelves;
            _model = new StoreViewModel(() => feed.Shelves, () => feed.Loading, feed.Games, UnifiedStore.SearchAsync,
                host.OpenStoreProduct, OpenViewAll, lead: () => feed.Sale?.Title);
            var drawn = arrange(_model, () => Items);
            var layout = drawn?.Plan ?? StoreLayout.LastResort();
            _drawn = DrawnRegions.Of(drawn);
            Focus = _drawn != null ? DrawnRegions.Focus(layout, _model, () => _drawn) : StoreLayout.Focus(layout);
            _model.ResultsChanged += ShowStore;
            _model.StatusChanged += UpdateInfo;
            // Narrowed to other storefronts: the block (already picked again) and the rows show their games, at their prices.
            _model.StoresChanged += () =>
            {
                UpdateFront();
                ShowStore();
                UpdateInfo();
                if (!_feed.Loading) _ = EnrichVisibleAsync();
            };
            Action changed = () =>
            {
                _model.ShelvesChanged();
                // Loading: the header steps aside and the shelves say so. Loaded: the front and shelves fill in, then their prices.
                if (!_feed.Loading) PickFront();
                ShowStore();
                UpdateInfo();
                if (!_feed.Loading) _ = EnrichVisibleAsync();
            };
            // The feed outlives the page (ShellSession): the subscriptions go with the page's lifetime.
            host.Lifetime.On(() => feed.Changed += changed, () => feed.Changed -= changed, "StoreFeed.Changed");
            host.Lifetime.On(() => feed.PricesChanged += RefreshPrices, () => feed.PricesChanged -= RefreshPrices, "StoreFeed.PricesChanged");
            // A page built again for a theme (MainWindow.RebuildShell) gets a feed that has already loaded and won't say so
            // again: the tab fills in from it when it is first shown.
            _feedChanged = changed;
            _catchUp = feed.Loaded || feed.Loading;

            shelves.SetHeader(_front);
            shelves.SelectedWithPointer += host.SelectContentWithPointer;
            shelves.Activated += tile => _model.Run(StoreViewModel.Open, Cursor(tile));
            shelves.ChipActivated += chip =>
            {
                if (chip >= 0 && chip < _chipActions.Count) _chipActions[chip]();
            };
            shelves.CurrentArtChanged += host.UpdateAmbient;
            title.Text = L10n.Get("Store");
            title.SizeChanged += (_, _) => AlignInfo();
            info.SizeChanged += (_, _) => AlignInfo();
            UpdateInfo();
            SearchBoxChrome.Apply(searchBox);
            searchBox.KeyDown += SearchBox_KeyDown;
            searchBox.TextChanged += (_, _) => _model.Run(StoreViewModel.SearchTyped, searchBox.Text);
            searchBox.GotFocus += (_, _) => host.RefreshFocus();
            searchBox.LostFocus += (_, _) => host.RefreshFocus();
        }

        public string Id => "store";
        public FrameworkElement View => _view;
        public string? FocusId => _shelves.Current?.Id;

        /// <summary>The cheapest copy of the game under the cursor, for ≡ Options.</summary>
        public object? OptionsItem => _shelves.Current is StoreItem tile && _model.GameFor(Cursor(tile)) is StoreGame game ? _model.Best(game)?.Item : null;

        public void Activate()
        {
            if (_catchUp)
            {
                _catchUp = false;
                _feedChanged?.Invoke();
            }
            // Revisiting keeps the laid-out shelves and only refreshes their prices and statuses (StoreFeed.Load), which
            // is cheap: a title's library entry is looked up once per library (LibraryFeed.EntryForTitle), a badge is only
            // written when its words change, and the featured block only rebinds the cards whose words changed.
            long t = FrameProbe.Stamp();
            _feed.Load();
            FrameProbe.AddWorkSince("tab:activate:store:load", t);
        }

        // The feed's change handler, run once on the first show when the feed had loaded before this tab was made.
        private Action? _feedChanged;
        private bool _catchUp;

        public void Deactivate() { }

        public bool HandleInput(PadButton button)
        {
            if (_drawn != null && _drawn.Input(_host, this, button)) return true;
            switch (button)
            {
                case PadButton.Y: _host.BeginSearch(); break;
                case PadButton.B when _model.Results != null: _searchBox.Text = ""; break;
                case PadButton.B: _host.GoHome(); break;
                default:
                    // Up from the top shelf reaches the search box, like the Library and Game Pass.
                    if (!_shelves.Handle(button)) _host.Leave(button);
                    break;
            }
            return true;
        }

        public void AddHints(List<(string Glyph, string Label)> hints)
        {
            hints.Add(("A", L10n.Get("Open"))); hints.Add(("Y", L10n.Get("Search"))); hints.Add(("B", L10n.Get("Home")));
        }

        public void RefreshFocus()
        {
            // One cursor: while the search box has it, the shelves' ring steps aside.
            _searchFrame.BorderBrush = _host.SearchHasCursor(this) ? Palette.FocusRingBrush : NoRing;
            _shelves.SetRingVisible(_host.CursorInContent);
            _drawn?.ShowCursor(_host, this);
        }

        private StoreTile Cursor(StoreItem tile) => new(tile.Id, _shelves.HeaderFocused);

        // ── Shelves ─────────────────────────────────────────────────────

        public string? AmbientArt => _shelves.CurrentArtPath;

        public void Present(bool browsing, bool launcher) => _shelves.SetActive(browsing, keepArtwork: launcher);

        private void AlignInfo() => _info.Translation =
            new System.Numerics.Vector3(0, (float)(_title.BaselineOffset - _info.BaselineOffset), 0);

        private void UpdateInfo()
        {
            var search = _model.SearchState;
            _info.Text = search.Status switch
            {
                StoreSearchStatus.Searching => L10n.Format("SearchingFor0", search.Query),
                StoreSearchStatus.Done => search.Found == 0 ? L10n.Format("NothingFoundFor0", search.Query) : L10n.Format("0ResultsFor1", search.Found, search.Query),
                StoreSearchStatus.Failed => L10n.Get("SearchFailedCheckYourConnection"),
                _ => _feed.Loading ? L10n.Get("LoadingTheStore") : SaleLine(),
            };
        }

        /// <summary>
        /// The line beside the title at rest: the seasonal sale that runs (and the day it ends, when the store said), then
        /// how many of the games shown are on sale and how much the best takes off; the Store's tagline with neither.
        /// </summary>
        private string SaleLine()
        {
            var (count, best) = StoreSale.Summary(_model.Sections().SelectMany(section => section.Games), _model.Stores);
            string? counted = count == 0 ? null
                : count == 1 ? L10n.Format("StoreOneOnSale0", best) : L10n.Format("Store0OnSaleUpTo1", count, best);
            // The sale is named while its shelf shows: not once the Store is narrowed to other storefronts.
            string? sale = _feed.Sale is { } running && _model.Sections().Any(section => section.Title == running.Title) ? SaleName(running) : null;
            return sale != null && counted != null ? $"{sale} · {counted}" : sale ?? counted ?? L10n.Get("StoreFrontSubtitle");
        }

        /// <summary>A seasonal sale as the title's line names it: "Steam Winter Sale, until 4 January", or its name alone when its last day isn't published.</summary>
        private static string SaleName(SaleEvent sale)
        {
            string name = UnifiedStore.ShelfLabel(sale.Title);
            return sale.Dated ? L10n.Format("SaleUntil1", name, sale.Ends.ToLocalTime().ToString("M")) : name;
        }

        private void PickFront()
        {
            long t = FrameProbe.Stamp();
            _model.PickFront();
            UpdateFront();
            FrameProbe.AddWorkSince("store:front", t);
        }

        private void UpdateFront()
        {
            if (_model.Front is not { Feature: { } feature } picks) { _front.Update(new(null)); return; }

            static string Label(string shelf) => shelf switch
            {
                "Top sellers" => L10n.Get("FrontTopSeller"),
                "New releases" => L10n.Get("FrontNewRelease"),
                _ => UnifiedStore.ShelfLabel(shelf),
            };

            FrontCard? Spot(FrontPicks.Pick<StoreGame>? pick)
            {
                if (pick == null) return null;
                var game = pick.Game;
                var label = pick.Shelf == "Free games"
                    ? PriceWithStore(UnifiedStore.PriceLabel(game.EpicPromotion), GameSource.Epic) : Label(pick.Shelf);
                var best = _model.Best(game);
                return new FrontCard(FrontStoreItem(game), Label: label, Detail: OfferPrice(best), Regular: RegularPrice(best),
                    Accent: _model.Sale(game) is { Local: true } sale ? SalePill(sale) : null);
            }

            var chips = new List<FrontChip>();
            bool included = feature.Game.Offers.Any(offer => offer.GamePass);
            foreach (var offer in feature.Game.Offers.Where(offer => offer.Price != null).OrderBy(offer => offer.Price).Take(included ? 3 : 4))
            {
                bool lowest = chips.Count == 0;
                chips.Add(new FrontChip(UnifiedStore.StoreName(offer.Source), OfferPrice(offer), lowest ? RegularPrice(offer) : null, Lowest: lowest,
                    Sale: lowest && FrontPicks.Discount(offer.Price, offer.Regular) is int off ? L10n.Format("SaleBadge", off) : null));
            }
            if (included) chips.Add(new FrontChip(L10n.Get("GamePass"), L10n.Get("Included"), Included: true));

            FrontPanel? deals = null;
            // The Deals shelf as the rows show it: narrowed to the picked storefronts, like the deals taken from it.
            if (picks.Deals.Count > 0 && _model.Sections().FirstOrDefault(section => section.Title == "Deals") is StoreSection dealShelf)
            {
                var stores = _model.Stores;
                var rows = picks.Deals.Select(game =>
                {
                    var best = _model.Best(game);
                    bool local = best?.Price != null;
                    // The deal the game was listed for, when it is at a storefront that shows.
                    var quote = game.FeaturedDeal is { } listed && (stores.Count == 0 || stores.Contains(listed.Source)) ? game.FeaturedDeal : null;
                    int? percent = local ? FrontPicks.Discount(best!.Price, best.Regular) : quote?.Savings;
                    var detail = local ? PriceWithStore(OfferPrice(best), best!.Source)
                        : quote is { Price: string price } deal ? PriceWithStore(price, deal.Source) : null;
                    return new FrontCard(FrontStoreItem(game), Detail: detail,
                        Accent: percent is int value ? L10n.Format("PercentOff", value) : null);
                }).ToList();
                deals = new FrontPanel(UnifiedStore.ShelfLabel("Deals"), ViewAllTile(dealShelf.Index, dealShelf.Games.Count), rows);
            }

            var label = feature.Shelf == "Top sellers" ? L10n.Get("FrontTopSeller") : UnifiedStore.ShelfLabel(feature.Shelf);
            _front.Update(new(new FrontCard(FrontStoreItem(feature.Game), Label: label, Chips: chips),
                Spot(picks.TopSpot), Spot(picks.BottomSpot), Right: deals));
        }

        private static string OfferPrice(StoreOffer? offer) =>
            offer is { GamePass: true, Price: null, PriceText: "Game Pass" } ? L10n.Get("GamePass") : UnifiedStore.PriceLabel(offer?.PriceText);

        private static string? RegularPrice(StoreOffer? offer) =>
            offer?.RegularText != offer?.PriceText ? offer?.RegularText : null;

        private static string? PriceWithStore(string price, GameSource source) =>
            price.Length == 0 ? null : $"{price} · {UnifiedStore.StoreName(source)}";

        /// <summary>A discount as its pill says it: "-60%".</summary>
        private static string SalePill(StoreSale sale) => L10n.Format("SaleBadge", sale.Percent);

        private static StoreItem FrontStoreItem(StoreGame game) => new()
        {
            Id = game.Key, Title = game.Title, HeroUrl = game.HeroUrl, WideUrl = game.WideUrl, CoverUrl = game.CoverUrl,
        };

        private StoreItem Tile(StoreGame g) => new()
        {
            Id = g.Key, Title = g.Title, WideUrl = g.WideUrl ?? g.HeroUrl ?? g.CoverUrl, Source = _model.Best(g)?.Source ?? GameSource.Steam,
        };

        private void ShowStore()
        {
            long t = FrameProbe.Stamp(), lap = t;
            _shelves.ShowHeader(_model.ShowsFront);
            FrameProbe.AddWorkSince("store:show:header", lap);
            lap = FrameProbe.Stamp();
            var sections = _model.Sections();
            var shelves = sections.Select(section =>
            {
                var tiles = section.Shown.Select(Tile).ToList();
                if (section.ViewAll) tiles.Add(ViewAllTile(section.Index, section.Games.Count));
                return new Shelf(section.IsResults ? L10n.Format("ResultsFor0", section.Title) : UnifiedStore.ShelfLabel(section.Title), tiles);
            }).ToList();
            SetChips(sections);
            FrameProbe.AddWorkSince("store:show:sections", lap);
            lap = FrameProbe.Stamp();
            // The rows in view are built at once and the rest over the next frames (ShelfView.SetShelves).
            _shelves.SetShelves(shelves, _feed.Loaded ? L10n.Get("CouldnTLoadTheStoreCheckConnection") : L10n.Get("Loading"), Badge);
            FrameProbe.AddWorkSince("store:show:shelves", lap);
            FrameProbe.AddWorkSince("store:show", t);
        }

        private static StoreItem ViewAllTile(int shelf, int count) => new() { Id = StoreViewModel.ViewAllId(shelf), Title = L10n.Format("ViewAll0", count), OpensList = true };

        /// <summary>What each chip does when it is chosen, in the chips' order.</summary>
        private List<Action> _chipActions = new();

        /// <summary>
        /// The chips over the featured block: the storefronts to narrow the Store to (All stores, then each store, light
        /// while it is picked), then the lists to open: every sale at once, and each shelf, a running seasonal sale's in the
        /// accent colour. They step aside with the block while results show or the Store loads.
        /// </summary>
        private void SetChips(IReadOnlyList<StoreSection> sections)
        {
            var chips = new List<ShelfChip>();
            var actions = new List<Action>();
            if (_model.ShowsFront)
            {
                var stores = _model.Stores;
                var choices = _model.StoreChoices();
                if (choices.Count > 0)
                {
                    chips.Add(new ShelfChip(L10n.Get("AllStores"), On: stores.Count == 0));
                    actions.Add(() => _model.SetStores(Array.Empty<GameSource>()));
                }
                foreach (var store in choices)
                {
                    chips.Add(new ShelfChip(UnifiedStore.StoreName(store), On: stores.Contains(store)));
                    actions.Add(() => _model.ToggleStore(store));
                }
                bool first = true;
                void AddList(string title, bool accent, Action open)
                {
                    chips.Add(new ShelfChip(UnifiedStore.ShelfLabel(title), Accent: accent, StartsGroup: first));
                    actions.Add(open);
                    first = false;
                }
                var sales = _model.Sales();
                if (sales.Games.Count > 0) AddList(sales.Title, true, () => _model.OpenSales());
                foreach (var section in sections)
                {
                    if (section.IsResults || section.Games.Count == 0) continue;
                    int index = section.Index;
                    // A shelf's chip opens its whole list, as the shelf's own View all does.
                    AddList(section.Title, section.Title == _feed.Sale?.Title,
                        () => _model.Run(StoreViewModel.Open, new StoreTile(StoreViewModel.ViewAllId(index), false)));
                }
            }
            _chipActions = actions;
            _shelves.SetChips(chips);
        }

        private StoreProjection? _items;

        /// <summary>
        /// The fields of the Store's games (<c>store.front</c>, <c>store.games</c>) for a layout's templates, in the shelves'
        /// own words: the price as the game's page shows its cheapest copy, the badge as its tile shows it, and whether a
        /// copy is installed. Made when first asked for; each field is worked out only when a template reads it.
        /// </summary>
        public IItemProjection Items => _items ??= new StoreProjection(
            price: item => item is StoreGame g ? OfferPrice(_model.Best(g)) : "",
            badge: item => item is StoreGame g ? Words(Badge(Tile(g))) : null,
            installed: item => item is StoreGame g && _host.EntryForTitle(g.Title)?.Installed == true);

        /// <summary>
        /// Your status for a game tile, or its price (the lowest across stores, or across the storefronts the Store is
        /// narrowed to). A game on sale says how much is off in a pill before the price, with the price it was struck
        /// through after it.
        /// </summary>
        private ShelfBadge? Badge(StoreItem tile)
        {
            if (StoreViewModel.IsViewAll(tile.Id)) return null;
            if (!_feed.Games.TryGetValue(tile.Id, out var g)) return null;
            var entry = _host.EntryForTitle(g.Title);
            if (entry?.Installed == true) return new ShelfBadge(L10n.Get("Installed"));
            var job = g.Offers.Select(o => o.Item).Where(i => i != null).Select(i => DownloadManager.Find(i!)).FirstOrDefault(j => j is { Active: true });
            if (job != null) return ShelfBadge.Of(job.Badge);
            if (entry?.Owned.Count > 0) return new ShelfBadge(L10n.Get("Owned"));
            var best = _model.Best(g);
            if (best is { GamePass: true, Price: null }) return new ShelfBadge(L10n.Get("GamePass"));
            var sale = _model.Sale(g);
            // A deal known only from the deals list so far says its own price, until the stores' prices are fetched.
            var text = sale is { Local: false } ? sale.Price ?? "" : UnifiedStore.PriceLabel(best?.PriceText);
            if (sale != null) return new ShelfBadge(text, SalePill(sale), sale.Regular);
            if (text.Length == 0) return null;
            // No discount to work out, but a price it was (a game free for now, a price only known as text): struck through.
            if (RegularPrice(best) is string was) return new ShelfBadge(text, Was: was);
            // A game you could buy that Game Pass also includes says so beside its price.
            return new ShelfBadge(g.Offers.Any(o => o.GamePass) ? $"{text} · {L10n.Get("GamePass")}" : text);
        }

        /// <summary>A tile's badge in one line, for a grid's cover and a layout's template, which have no pill or struck text: "-60% · €19.99", "Free now  (was €19.99)".</summary>
        private static string? Words(ShelfBadge? badge) =>
            badge is { Sale: null, Was: string was } ? badge.Text + L10n.Format("WasPrice", was) : badge?.Words;

        /// <summary>Fill in every store's price for the tiles on screen, a few at a time.</summary>
        private async Task EnrichVisibleAsync()
        {
            // A later call (the shelves loaded again, another storefront picked) takes over: this one stops at its next step.
            int run = ++_enrichRun;
            var attempted = new HashSet<StoreGame>();
            while (true)
            {
                var shelves = _feed.Shelves;
                var visible = _model.Previewed(shelves).Where(game => !game.Enriched && attempted.Add(game)).ToList();
                foreach (var batch in visible.Chunk(2))
                {
                    await Task.WhenAll(batch.Select(UnifiedStore.EnrichAsync));
                    if (run != _enrichRun || !ReferenceEquals(shelves, _feed.Shelves) || _feed.Loading) return;
                    RefreshPrices();
                    await Task.Delay(400); // spread requests out so price services don't rate-limit us
                    if (run != _enrichRun || !ReferenceEquals(shelves, _feed.Shelves) || _feed.Loading) return;
                }
                // Details can identify hardware or an add-on the earlier checks missed. The replacement games need prices too.
                if (shelves.All(shelf => shelf.Games.All(game => game.IsGame))) return;
                _feed.RemoveNonGames();
                PickFront();
                ShowStore();
            }
        }

        private int _enrichRun;

        private void RefreshPrices()
        {
            long t = FrameProbe.Stamp();
            UpdateFront();
            // The count of games on sale follows the prices as they come in.
            UpdateInfo();
            long badges = FrameProbe.Stamp();
            FrameProbe.AddWorkSince("store:prices:front", t);
            _shelves.UpdateBadges(Badge);
            // The chip for every sale comes and goes with them; nothing changes while the chips stay the same.
            SetChips(_model.Sections());
            FrameProbe.AddWorkSince("store:prices:badges", badges);
            FrameProbe.AddWorkSince("store:prices", t);
        }

        private void OpenViewAll(StoreSection section)
        {
            // The results' grid says what was searched; a shelf's has the shelf's title.
            string title = section.IsResults ? L10n.Format("ResultsFor0", section.Title) : UnifiedStore.ShelfLabel(section.Title);
            var items = section.Games.Select(g => new CoverItem
            {
                Title = g.Title, Tag = g, Badge = Words(Badge(Tile(g))) ?? "",
                Artwork = () => ArtworkService.StoreArtAsync(g.CoverUrl ?? g.WideUrl, g.Title, ArtKind.Cover, $"store_u_{g.Key}_cover"),
            });
            _host.OpenCatalogGrid<StoreGame>(L10n.Get("Store"), title, items, _host.OpenStoreProduct);
        }

        // ── Search: a box at the top of the Store; results appear as you type ──

        public bool SearchEditing => _searchBox.FocusState != FocusState.Unfocused;

        public void BeginTyping()
        {
            _searchBox.Focus(FocusState.Keyboard);
            _searchBox.SelectAll();
            OnScreenKeyboard.Show();
        }

        public void SubmitSearch() => _model.Run(StoreViewModel.Search, _searchBox.Text);

        private void SearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; SubmitSearch(); _host.LeaveSearch(false); }
            else if (e.Key is VirtualKey.Escape or VirtualKey.Down) { e.Handled = true; _host.LeaveSearch(false); }
            else if (e.Key == VirtualKey.Up) { e.Handled = true; _host.LeaveSearch(true); }
        }
    }
}
