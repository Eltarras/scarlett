using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The screens moved out of ShellPage (docs/modular-architecture.md, phase 2), and what the shell offers them.
    public sealed partial class ShellPage : IShellHost
    {
        /// <summary>Friends from every linked service: the Friends tab, and Home's "is playing" line.</summary>
        private readonly FriendsFeed _friendsFeed;

        /// <summary>The Store's shelves and games: the Store tab, the game page's store data, and Game Pass games opened there.</summary>
        private readonly StoreFeed _storeFeed;

        /// <summary>Game Pass's catalog and lists: the Game Pass tab, and the Store's Game Pass shelf.</summary>
        private readonly GamePassFeed _gamePassFeed;

        /// <summary>The Game Pass tab, which ≡ Options asks for its focused game.</summary>
        private readonly GamePassSurface _gamePassSurface;

        /// <summary>The Store tab, which ≡ Options asks for its focused game.</summary>
        private readonly StoreSurface _storeSurface;

        /// <summary>The tabs, in <see cref="Tab"/>'s order. The ones not moved out yet are <see cref="LegacyTab"/>s.</summary>
        private readonly ISurface[] _tabSurfaces;

        private readonly SurfaceStack _surfaces = new();

        private ISurface SurfaceOf(Tab tab) => _tabSurfaces[(int)tab];

        /// <summary>Called by the constructor, once the XAML is loaded and <see cref="_friendsFeed"/>, <see cref="_gamePassSurface"/> and <see cref="_storeSurface"/> exist.</summary>
        private ISurface[] CreateTabSurfaces() => new ISurface[]
        {
            new LegacyTab("home", HomeView, HomeInput, AddHomeHints),
            new LegacyTab("library", LibraryView, LibraryInput, AddLibraryHints),
            _gamePassSurface,
            _storeSurface,
            new FriendsSurface(this, _friendsFeed, FriendsView),
        };

        bool IShellHost.IsShowing(ISurface surface) => SurfaceOf(_tab) == surface;

        bool IShellHost.HasFocus(ISurface surface) => _zone == Zone.Content && SurfaceOf(_tab) == surface;

        void IShellHost.UpdateFooter() => UpdateFooter();

        void IShellHost.GoHome() => ShowTab(Tab.Home);

        void IShellHost.LeaveContent(PadButton button) => LeaveContent(button, hasRail: false);

        void IShellHost.OpenTitle(string title)
        {
            if (EntryForTitle(title) is LibraryEntry entry) OpenLaunchEntry(entry);
            else OpenStoreProduct(new StoreGame { Key = UnifiedStore.Key(title), Title = title });
        }

        LibraryEntry? IShellHost.EntryForTitle(string title) => EntryForTitle(title);

        Task IShellHost.LoadSquareArtAsync(Game game, Grid tile) => LoadSquareArtAsync(game, tile);

        void IShellHost.OpenUri(string uri) => _ = OpenUriAsync(uri);

        void IShellHost.OpenStoreProduct(StoreGame game) => OpenStoreProduct(game);

        void IShellHost.OpenCatalogGrid<T>(string eyebrow, string title, IEnumerable<CoverItem> items, Action<T> open) =>
            OpenCatalogGrid(eyebrow, title, items, open);

        void IShellHost.RefreshFocus() => RefreshFocusVisuals();

        bool IShellHost.CursorInContent => _zone == Zone.Content && !CursorOnSearch;

        bool IShellHost.SearchHasCursor(ISurface surface) => _zone == Zone.Content && CursorOnSearch && SurfaceOf(_tab) == surface;

        void IShellHost.SelectSearch() => SelectSearch();

        void IShellHost.BeginSearch() => BeginSearch();

        void IShellHost.LeaveSearch(bool toHeader) => LeaveSearch(toHeader);

        void IShellHost.SelectContentWithPointer() => SelectCatalogContent();

        bool IShellHost.LauncherIsActive => LauncherIsActive;

        void IShellHost.RefreshPresentation() => RefreshPresentation();

        void IShellHost.UpdateAmbient() => UpdateAmbient();
    }
}
