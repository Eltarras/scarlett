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
    /// Game Pass on PC: the catalog, the curated lists' product IDs and the list games not in the catalog yet (loaded
    /// once, then kept). Shared: the Game Pass tab shows them, and the Store's Game Pass shelf takes the catalog. Lives
    /// on the UI thread.
    /// </summary>
    internal sealed class GamePassFeed
    {
        private Task<List<StoreItem>>? _catalogTask;

        /// <summary>Every game included with Game Pass on PC.</summary>
        public List<StoreItem> Catalog { get; private set; } = new();

        /// <summary>The curated lists' product IDs, by their fixed English titles (StoreCatalog.GamePassLists).</summary>
        public Dictionary<string, List<string>> Lists { get; private set; } = new();

        /// <summary>Games on the lists that aren't in the catalog, e.g. coming soon.</summary>
        public List<StoreItem> Extras { get; private set; } = new();

        /// <summary>A load has started since the lists were last refreshed (it may still be running).</summary>
        public bool Requested { get; private set; }

        /// <summary>The last load has finished (or failed).</summary>
        public bool Ready { get; private set; }

        public bool Loading => Requested && !Ready;

        /// <summary>The catalog started or finished loading.</summary>
        public event Action? Changed;

        /// <summary>A download started, moved on or finished: the tiles' badges and the featured block's details update.</summary>
        public event Action? BadgesChanged;

        /// <summary>The store IDs of installed games, which Game Pass marks Installed and the Store's Game Pass shelf leaves out.</summary>
        public static HashSet<string> InstalledIds() =>
            LibraryService.Games.Where(g => g.StoreId != null).Select(g => g.StoreId!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>Loads the catalog once; <paramref name="force"/> fetches it again.</summary>
        public async void Load(bool force = false)
        {
            if (Loading || (Requested && !force)) return;
            Requested = true;
            Ready = false;
            Changed?.Invoke();
            try
            {
                Catalog = await FetchCatalogAsync(force);
                Lists = await StoreCatalog.GamePassListIdsAsync(force);
                var known = Catalog.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var missing = Lists.Values.SelectMany(v => v).Where(id => !known.Contains(id)).Distinct().ToList();
                Extras = missing.Count > 0 ? await StoreCatalog.GamePassExtrasAsync(missing, force) : new();
            }
            catch (Exception ex) { DebugLogger.Log($"[GamePass] load failed: {ex.Message}"); }
            Ready = true;
            Changed?.Invoke();
        }

        /// <summary>Settings' store refresh: the next <see cref="Load"/> fetches the catalog again.</summary>
        public void Invalidate() => Requested = false;

        /// <summary>The catalog for the Store's Game Pass shelf: the one loaded here, or fetched (fetched again when forced).</summary>
        public Task<List<StoreItem>> CatalogAsync(bool force) =>
            Requested && Ready ? Task.FromResult(Catalog) : FetchCatalogAsync(force);

        public void RefreshBadges() => BadgesChanged?.Invoke();

        // The Store needs the base catalog too. Share it if both tabs are opened while it loads.
        private Task<List<StoreItem>> FetchCatalogAsync(bool force) =>
            _catalogTask is { IsCompleted: false } && !force ? _catalogTask : (_catalogTask = StoreCatalog.GamePassAsync(force));
    }
}
