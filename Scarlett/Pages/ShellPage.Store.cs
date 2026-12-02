using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.System;

namespace Scarlett.Pages
{
    // The unified Store: every game listed once with its lowest price; a product page with every store's
    // offer, description, screenshots and trailers. Buying is the only hand-off to a store (checkout).
    public sealed partial class ShellPage
    {
        private const int ShelfPreview = 5;

        private readonly Dictionary<string, StoreGame> _storeGames = new();
        private List<(string Title, List<StoreGame> Games)> _shelves = new();
        private (string Query, List<StoreGame> Results)? _search;

        // ── Shelves ─────────────────────────────────────────────────────

        private async void EnsureStoreLoaded(bool force = false)
        {
            ShowStore();
            if (_storeLoaded && !force) return;
            _storeLoaded = true;
            StoreInfoText.Text = "Loading the store…";
            try
            {
                if (!_gpLoaded) { _gpLoaded = true; _gamePass = await StoreCatalog.GamePassAsync(); ShowGamePass(); }
                var installedStore = LibraryService.Games.Where(g => g.StoreId != null).Select(g => g.StoreId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
                _shelves = await UnifiedStore.ShelvesAsync(_gamePass.Where(g => !installedStore.Contains(g.Id)));
                foreach (var (_, games) in _shelves) foreach (var g in games) _storeGames[g.Key] = g;
            }
            catch (Exception ex) { DebugLogger.Log($"[Store] load failed: {ex.Message}"); }
            StoreInfoText.Text = "";
            ShowStore();
            _ = EnrichVisibleAsync();
        }

        private static StoreItem Tile(StoreGame g) => new()
        {
            Id = g.Key, Title = g.Title, WideUrl = g.WideUrl ?? g.HeroUrl ?? g.CoverUrl, Source = g.Cheapest?.Source ?? GameSource.Steam,
        };

        private void ShowStore()
        {
            var shelves = new List<Shelf>();
            if (_search is (string query, List<StoreGame> results))
                shelves.Add(new Shelf($"Results for \"{query}\"", results.Take(ShelfPreview).Select(Tile).Append(ViewAllTile(-1, results.Count)).ToList()));
            for (int i = 0; i < _shelves.Count; i++)
            {
                var (title, games) = _shelves[i];
                var tiles = games.Take(ShelfPreview).Select(Tile).ToList();
                if (games.Count > ShelfPreview) tiles.Add(ViewAllTile(i, games.Count));
                shelves.Add(new Shelf(title, tiles));
            }
            StoreShelves.SetShelves(shelves, _storeLoaded ? "Couldn't load the store. Check your connection." : "Loading…", StoreBadge);
        }

        private static StoreItem ViewAllTile(int shelf, int count) => new() { Id = $"viewall:{shelf}", Title = $"View all ({count})" };

        /// <summary>Price (lowest across stores) or your status for a game tile.</summary>
        private string? StoreBadge(StoreItem tile)
        {
            if (tile.Id.StartsWith("viewall:")) return null;
            if (!_storeGames.TryGetValue(tile.Id, out var g)) return null;
            var entry = _entries.FirstOrDefault(e => e.Key == NormKey(g.Title));
            if (entry?.Installed == true) return "Installed";
            var job = g.Offers.Select(o => o.Item).Where(i => i != null).Select(i => DownloadManager.Find(i!)).FirstOrDefault(j => j is { Active: true });
            if (job != null) return job.Badge;
            if (entry?.Owned.Count > 0) return "Owned";
            var best = g.Cheapest;
            if (best == null) return null;
            if (best.GamePass && best.Price == null) return "Game Pass";
            var text = best.PriceText ?? "";
            if (best.RegularText != null && best.RegularText != best.PriceText) text += "  (was " + best.RegularText + ")";
            return text.Length > 0 ? text : null;
        }

        /// <summary>Fill in every store's price for the tiles on screen, a few at a time.</summary>
        private async Task EnrichVisibleAsync()
        {
            var visible = _shelves.SelectMany(s => s.Games.Take(ShelfPreview)).Where(g => !g.Enriched).ToList();
            foreach (var batch in visible.Chunk(2))
            {
                await Task.WhenAll(batch.Select(UnifiedStore.EnrichAsync));
                await Task.Delay(400); // spread requests out so price services don't rate-limit us
                DispatcherQueue.TryEnqueue(() => StoreShelves.UpdateBadges(StoreBadge));
            }
            // Drop anything that turned out to be hardware (details say so).
            if (_shelves.Any(s => s.Games.Any(g => g.IsHardware)))
                DispatcherQueue.TryEnqueue(() =>
                {
                    _shelves = _shelves.Select(s => (s.Title, s.Games.Where(g => !g.IsHardware).ToList())).ToList();
                    ShowStore();
                });
        }

        private void OnShelfActivated(StoreItem tile)
        {
            if (tile.Id.StartsWith("viewall:"))
            {
                int i = int.Parse(tile.Id["viewall:".Length..]);
                (string title, List<StoreGame> games) = i < 0 && _search is (string q, List<StoreGame> r) ? ($"Results for \"{q}\"", r) : _shelves[Math.Max(0, i)];
                OpenViewAll(title, games);
                return;
            }
            if (_storeGames.TryGetValue(tile.Id, out var g)) OpenStoreProduct(g);
        }

        private void OpenViewAll(string title, List<StoreGame> games)
        {
            var grid = new CoverGrid { Height = 520 };
            grid.SetColumns(6, 150, 232);
            var items = games.Select(g =>
            {
                var item = new CoverItem { Title = g.Title, Tag = g, Badge = StoreBadge(Tile(g)) ?? "" };
                var url = g.CoverUrl ?? g.WideUrl;
                _ = ArtworkService.StoreArtAsync(url, g.Title, ArtKind.Cover, $"store_u_{g.Key}_cover").ContinueWith(t => DispatcherQueue.TryEnqueue(() => item.SetArt(t.Result)), TaskScheduler.Default);
                return item;
            }).ToList();
            grid.SetItems(items, "Nothing here.");
            grid.Activated += item => { if (item.Tag is StoreGame g) { CloseAllPanels(); OpenStoreProduct(g); } };
            var p = new PadPanel(PanelSide.Full, "Store", title) { Extra = grid };
            p.List.Visibility = Visibility.Collapsed;
            p.ExtraInput = b => b != PadButton.B && grid.Handle(b);
            p.SetHints(("A", "Open"), ("B", "Back"));
            Push(p);
        }

        private void StoreInput(PadButton b)
        {
            if (SearchFocused)
            {
                // In the search box: A searches now, B / Down go back to the results.
                if (b == PadButton.A) _ = RunSearchAsync(StoreSearchBox.Text, 0);
                if (b is PadButton.A or PadButton.B or PadButton.Down) LeaveStoreSearch();
                return;
            }
            switch (b)
            {
                case PadButton.Y: OpenStoreSearch(); break;
                case PadButton.B when _search != null: StoreSearchBox.Text = ""; _search = null; ShowStore(); break;
                case PadButton.B: ShowTab(Tab.Home); break;
                default: if (!StoreShelves.Handle(b)) LeaveContent(b, hasRail: false); break;
            }
        }

        // ── Search: a box at the top of the Store; results appear as you type ──

        private CancellationTokenSource? _searchCts;
        private bool SearchFocused => StoreSearchBox.FocusState != FocusState.Unfocused;

        /// <summary>Y: jump into the search box (the touch keyboard comes up with it).</summary>
        private void OpenStoreSearch()
        {
            StoreSearchBox.Focus(FocusState.Keyboard);
            StoreSearchBox.SelectAll();
            try { Windows.UI.ViewManagement.InputPane.GetForCurrentView().TryShow(); } catch { }
        }

        private void LeaveStoreSearch() => Root.Focus(FocusState.Programmatic);

        private void StoreSearchBox_FocusChanged(object sender, RoutedEventArgs e) =>
            StoreSearchFrame.BorderBrush = SearchFocused ? RingBrush : NoRing;

        private void StoreSearchBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) { e.Handled = true; _ = RunSearchAsync(StoreSearchBox.Text, 0); LeaveStoreSearch(); }
            else if (e.Key == VirtualKey.Escape) { e.Handled = true; LeaveStoreSearch(); }
            else if (e.Key == VirtualKey.Down) { e.Handled = true; LeaveStoreSearch(); }
        }

        private void StoreSearchBox_TextChanged(object sender, TextChangedEventArgs e) => _ = RunSearchAsync(StoreSearchBox.Text, 450);

        /// <summary>Search every store (debounced while typing). An empty box goes back to the shelves.</summary>
        private async Task RunSearchAsync(string text, int delayMs)
        {
            _searchCts?.Cancel();
            var cts = _searchCts = new CancellationTokenSource();
            var q = text.Trim();
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs, cts.Token);
                if (q.Length == 0) { if (_search != null) { _search = null; ShowStore(); } return; }
                if (q.Length < 2 || _search?.Query == q) return;
                StoreInfoText.Text = $"Searching for \"{q}\"…";
                var results = await UnifiedStore.SearchAsync(q);
                if (cts.IsCancellationRequested) return;
                foreach (var g in results) _storeGames[g.Key] = g;
                _search = (q, results);
                ShowStore();
                StoreInfoText.Text = results.Count == 0 ? $"Nothing found for \"{q}\"" : $"{results.Count} results for \"{q}\"";
            }
            catch (TaskCanceledException) { }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Store] search failed: {ex.Message}");
                StoreInfoText.Text = "Search failed. Check your connection.";
            }
        }

    }
}
