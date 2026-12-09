using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The unified Store's games: its shelves (loaded once, then kept), and every game it has listed or found, by key.
    /// Shared: the Store tab shows the shelves, the game page takes a game's offers, description and media from the
    /// games, and Game Pass adds the games it opens there. Lives on the UI thread.
    /// </summary>
    internal sealed class StoreFeed
    {
        private readonly Func<bool, Task<List<StoreItem>>> _gamePassCatalog;
        private readonly Func<HashSet<string>> _installedIds;

        /// <param name="gamePassCatalog">Game Pass's catalog, for the Store's Game Pass shelf (fetched again when forced).</param>
        /// <param name="installedIds">The store IDs of installed games, which that shelf leaves out.</param>
        public StoreFeed(Func<bool, Task<List<StoreItem>>> gamePassCatalog, Func<HashSet<string>> installedIds)
        {
            _gamePassCatalog = gamePassCatalog;
            _installedIds = installedIds;
        }

        /// <summary>Every game the Store knows, by key: the shelves', search results, and Game Pass games opened as products.</summary>
        public Dictionary<string, StoreGame> Games { get; } = new();

        /// <summary>The shelves by their fixed English titles (UnifiedStore.ShelfLabel shows them), each game on one.</summary>
        public List<(string Title, List<StoreGame> Games)> Shelves { get; private set; } = new();

        public bool Loading { get; private set; }

        /// <summary>A load has finished (or failed) since the lists were last refreshed.</summary>
        public bool Loaded { get; private set; }

        /// <summary>The shelves started or finished loading.</summary>
        public event Action? Changed;

        /// <summary>Prices or what you own may have changed (a download, a game page's offers): the tiles' badges update.</summary>
        public event Action? PricesChanged;

        public async void Load(bool force = false)
        {
            if (Loading) return;
            // Keep the laid-out cards when revisiting. Only their prices and statuses may have changed.
            if (Loaded && !force) { RefreshPrices(); return; }
            Loading = true;
            Changed?.Invoke();
            try
            {
                var gamePass = await _gamePassCatalog(force);
                var installed = _installedIds();
                Shelves = await UnifiedStore.ShelvesAsync(gamePass.Where(g => !installed.Contains(g.Id)));
                foreach (var (_, games) in Shelves) foreach (var g in games) Games[g.Key] = g;
            }
            catch (Exception ex) { DebugLogger.Log($"[Store] load failed: {ex.Message}"); }
            Loaded = true;
            Loading = false;
            Changed?.Invoke();
        }

        /// <summary>Settings' store refresh: the next <see cref="Load"/> fetches the shelves again.</summary>
        public void Invalidate() => Loaded = false;

        public void RefreshPrices() => PricesChanged?.Invoke();

        /// <summary>Takes off the hardware and add-ons that games' details revealed (the earlier checks missed them).</summary>
        public void RemoveNonGames() =>
            Shelves = Shelves.Select(shelf => (shelf.Title, shelf.Games.Where(game => game.IsGame).ToList())).ToList();
    }
}
