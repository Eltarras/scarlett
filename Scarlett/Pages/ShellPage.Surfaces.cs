using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The screens moved out of ShellPage (docs/modular-architecture.md, phase 2), and what the shell offers them.
    public sealed partial class ShellPage : IShellHost
    {
        /// <summary>Quick Resume as Home shows it: the game page, the game menu and the living-room menus share it with Home.</summary>
        private readonly HomeFeed _homeFeed;

        /// <summary>The Home tab, which ≡ Options asks for the game its hero shows, and the shell tells when the cursor moves.</summary>
        private readonly HomeSurface _homeSurface;

        /// <summary>The library as titles: the Library tab, and the game page, ≡ Options and the other tabs finding a game's title.</summary>
        private readonly LibraryFeed _libraryFeed;

        /// <summary>The Library tab, which ≡ Options asks for its focused game, and the shell sends to a section.</summary>
        private readonly LibrarySurface _librarySurface;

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

        /// <summary>The game page, over the tabs; ≡ Options, the launch code and the shell's refreshes reach it here.</summary>
        private readonly GamePageSurface _gamePage;

        /// <summary>The loading screen and the hand-over to the game, behind the game page; MainWindow reaches it through the members below.</summary>
        private readonly LaunchSurface _launch;

        /// <summary>The Quick Resume screen, which Home, the game page and the game menu put up while a game wakes.</summary>
        private readonly ResumeTransition _resume;

        /// <summary>The control switch's progress window, the surface stack's modal layer while it is up.</summary>
        private readonly ControlSwitchSurface _controlSwitch;

        /// <summary>The living room's own menus (Quick settings, Running games, a checkout on the phone), which the game menu and Settings open.</summary>
        private readonly LivingRoomPanels _livingRoom;

        /// <summary>Scarlett's menu, over a game or over Home: MainWindow and the services reach it through the members below.</summary>
        private readonly GameMenuSurface _gameMenu;

        /// <summary>Settings, a panel on <see cref="_panels"/>: the shell opens it and builds its categories' rows.</summary>
        private readonly SettingsSurface _settings;

        /// <summary>The welcome tour, the surface stack's guide while it runs; the shell reaches it through the members below.</summary>
        private readonly WelcomeTourSurface _tour;

        /// <summary>
        /// What Scarlett's screens and (from phase 6) plugins contribute: the tabs, the Settings categories, the rows of
        /// ≡ Options. Scarlett's own are registered by the constructor.
        /// </summary>
        private readonly ContributionRegistry _contributions = new();

        /// <summary>
        /// The tabs (nav.tab), hidden ones too, in the header's order as the constructor registered them: the header's labels
        /// and the views go by their place here.
        /// </summary>
        private readonly IReadOnlyList<Contribution<NavTab, ScarlettSettingsData>> _tabs;

        private readonly SurfaceStack _surfaces = new();

        /// <summary>The tab showing: the surface stack's base (Home from the start).</summary>
        private ISurface ShowingTab => (ISurface)_surfaces.Base!;

        private int TabPlace(ISurface tab)
        {
            for (int i = 0; i < _tabs.Count; i++)
                if (_tabs[i].Value.Surface == tab) return i;
            return -1;
        }

        private ISurface TabById(string id) => _tabs.First(tab => tab.Id == id).Value.Surface;

        /// <summary>
        /// The built-in tabs (nav.tab), left to right along the header, a hundred apart so a plugin's page can go between two.
        /// Game Pass, the Store and Friends show unless their Hide* setting is on. Called by the constructor, once the XAML is
        /// loaded and <see cref="_friendsFeed"/>, <see cref="_homeSurface"/>, <see cref="_librarySurface"/>,
        /// <see cref="_gamePassSurface"/> and <see cref="_storeSurface"/> exist.
        /// </summary>
        private void RegisterTabs()
        {
            AddTab(_homeSurface, L10n.Get("Home"), "\uE80F", 0);                                      // Home
            AddTab(_librarySurface, L10n.Get("Library"), "\uE8F1", 100);                              // Library
            AddTab(_gamePassSurface, L10n.Get("GamePass"), "\uE7FC", 200, d => !d.HideGamePass, XboxMark); // The Xbox sphere, Game Pass's own mark
            AddTab(_storeSurface, L10n.Get("Store"), "\uE719", 300, d => !d.HideStore);               // Shop
            AddTab(new FriendsSurface(this, _friendsFeed, FriendsView), L10n.Get("Friends"), "\uE716", 400, d => !d.HideFriends); // People
        }

        /// <summary>A tab under its screen's ID, shown for the settings unless <paramref name="visible"/> says otherwise.</summary>
        private void AddTab(ISurface surface, string label, string glyph, int order, Func<ScarlettSettingsData, bool>? visible = null, string? outline = null) =>
            _contributions.Add(ShellContributions.Tabs, surface.Id, new NavTab(surface, label, glyph, outline), order, visible);

        /// <summary>The Xbox sphere in a 24×24 box (the outline from the Simple Icons set): the icon font has no Xbox or Game Pass mark.</summary>
        private const string XboxMark =
            "M4.102 21.033C6.211 22.881 8.977 24 12 24c3.026 0 5.789-1.119 7.902-2.967 1.877-1.912-4.316-8.709-7.902-11.417-3.582 2.708-9.779 9.505-7.898 11.417zm11.16-14.406c2.5 2.961 7.484 10.313 6.076 12.912C23.002 17.48 24 14.861 24 12.004c0-3.34-1.365-6.362-3.57-8.536 0 0-.027-.022-.082-.042-.063-.022-.152-.045-.281-.045-.592 0-1.985.434-4.805 3.246zM3.654 3.426c-.057.02-.082.041-.086.042C1.365 5.642 0 8.664 0 12.004c0 2.854.998 5.473 2.661 7.533-1.401-2.605 3.579-9.951 6.08-12.91-2.82-2.813-4.216-3.245-4.806-3.245-.131 0-.223.021-.281.046v-.002zM12 3.551S9.055 1.828 6.755 1.746c-.903-.033-1.454.295-1.521.339C7.379.646 9.659 0 11.984 0H12c2.334 0 4.605.646 6.766 2.085-.068-.046-.615-.372-1.52-.339C14.946 1.828 12 3.545 12 3.545v.006z";

        // ── Scarlett's menu, as MainWindow, the services and the rest of the shell ask for it ──

        public bool GameMenuOpen => _gameMenu.IsOpen;

        internal bool HomeMenuOpen => _gameMenu.HomeMenuOpen;

        /// <summary>The menu is open over a game (not over Home): the game's controller setup and Lossless Scaling wait.</summary>
        internal bool GameMenuOverGame => _gameMenu.OverGame;

        /// <summary>The game under the menu, when it is open over a game.</summary>
        internal Game? GameMenuGame => _gameMenu.MenuGame;

        /// <summary>The menu over a game (the Command Center button, Legion R, View + Menu, the keyboard shortcut).</summary>
        internal void OpenGameMenu(Game g, IntPtr hwnd, bool paused, bool allowFreeze, bool preferKeyboard, MenuBackdrop? backdrop = null, long pressedAt = 0)
        {
            HideWelcomeTour();
            _gameMenu.OpenGameMenu(g, hwnd, paused, allowFreeze, preferKeyboard, backdrop, pressedAt);
        }

        /// <summary>The menu over Home (<see cref="GameMenuSurface.OpenHomeMenu"/>), while Scarlett is up and the tour lets it open.</summary>
        internal void OpenHomeMenu(MenuTab? tab = null)
        {
            if (!_shellActive || _gameMenu.TourPreviewShowing) return;
            // The tour holds most presses back, so the menu would trap them: it opens only at the stop that teaches it.
            if (TourActive && _tour.Stop != TourStop.System) return;
            _gameMenu.OpenHomeMenu(tab);
        }

        /// <summary>View at Home: open the menu, or close it if it is open over Home.</summary>
        internal void ToggleHomeMenu()
        {
            if (HomeMenuOpen) _gameMenu.CloseHomeMenu();
            else if (!_gameMenu.IsOpen) OpenHomeMenu();
        }

        /// <summary>Back to the game: give it the screen again and unpause it (over Home, the menu just closes).</summary>
        public void ResumeFromMenu(bool unpause = true) => _gameMenu.ResumeFromMenu(unpause);

        internal void CloseGameMenuWindow() => _gameMenu.CloseGameMenuWindow();

        // ── Launching, as MainWindow and the rest of the shell ask for it ──

        /// <summary>The loading screen is kept on top while a game starts.</summary>
        internal bool GameStarting => _launch.GameStarting;

        /// <summary>The loading screen's own window goes for good (Scarlett is closing).</summary>
        internal void CloseLoadingSurface() => _launch.CloseLoadingSurface();

        /// <summary>Play on the game page (or on ≡ Options for the game it shows).</summary>
        private void ConfirmLaunch() => _launch.Launch();

        // ── The welcome tour, as the rest of the shell and MainWindow ask for it ──

        private bool TourActive => _tour.TourActive;

        /// <summary>Start the tour the first time the launcher shows Home after setup; keep it on screen while it runs.</summary>
        private void ShowWelcomeTourIfNeeded() => _tour.ShowWelcomeTourIfNeeded();

        /// <summary>Take the tour off screen without finishing it (the launcher went away); it starts over next time.</summary>
        private void HideWelcomeTour() => _tour.HideWelcomeTour();

        /// <summary>Settings → Updates and about → Take the tour.</summary>
        private void RestartWelcomeTour() => _tour.RestartWelcomeTour();

        /// <summary>The Command Center button while the tour asks for it: the tour shows its preview of the menu.</summary>
        internal bool TryOpenTourMenu() => _tour.TryOpenTourMenu();

        // ── What the shell offers its screens ──

        bool IShellHost.IsShowing(ISurface surface) => ShowingTab == surface;

        bool IShellHost.HasFocus(ISurface surface) => _zone == Zone.Content && ShowingTab == surface;

        void IShellHost.UpdateFooter() => UpdateFooter();

        void IShellHost.GoHome() => ShowTab(_homeSurface);

        void IShellHost.LeaveContent(PadButton button) => LeaveContent(button);

        void IShellHost.OpenTitle(string title)
        {
            if (_libraryFeed.EntryForTitle(title) is LibraryEntry entry) _gamePage.OpenEntry(entry);
            else _gamePage.OpenStoreProduct(new StoreGame { Key = UnifiedStore.Key(title), Title = title });
        }

        LibraryEntry? IShellHost.EntryForTitle(string title) => _libraryFeed.EntryForTitle(title);

        Task IShellHost.LoadSquareArtAsync(Game game, Grid tile) => _homeSurface.LoadSquareArtAsync(game, tile);

        void IShellHost.OpenUri(string uri) => _ = OpenUriAsync(uri);

        void IShellHost.OpenStoreProduct(StoreGame game) => _gamePage.OpenStoreProduct(game);

        void IShellHost.OpenCatalogGrid<T>(string eyebrow, string title, IEnumerable<CoverItem> items, Action<T> open) =>
            OpenCatalogGrid(eyebrow, title, items, open);

        void IShellHost.RefreshFocus() => RefreshFocusVisuals();

        bool IShellHost.CursorInContent => _zone == Zone.Content && !CursorOnSearch;

        bool IShellHost.SearchHasCursor(ISurface surface) => _zone == Zone.Content && CursorOnSearch && ShowingTab == surface;

        void IShellHost.SelectSearch() => SelectSearch();

        void IShellHost.BeginSearch() => BeginSearch();

        void IShellHost.LeaveSearch(bool toHeader) => LeaveSearch(toHeader);

        void IShellHost.SelectContentWithPointer() => SelectCatalogContent();

        bool IShellHost.LauncherIsActive => LauncherIsActive;

        void IShellHost.RefreshPresentation() => RefreshPresentation();

        void IShellHost.UpdateAmbient() => UpdateAmbient();

        bool IShellHost.PageOrMenuOpen => _gamePage.IsOpen || _gameMenu.IsOpen;

        bool IShellHost.RailHasCursor(ISurface surface) => _zone == Zone.Rail && ShowingTab == surface;

        void IShellHost.OpenEntry(LibraryEntry entry) => _gamePage.OpenEntry(entry);

        void IShellHost.OpenGame(Game game) => _gamePage.OpenGame(game);

        void IShellHost.OpenAchievements(Game game) => OpenAchievementsFromLibrary(game);

        void IShellHost.OpenRecentUnlocks() => OpenRecentUnlocks();

        void IShellHost.OpenAddProgram(bool isApp) => OpenAddPicker(isApp);

        void IShellHost.OpenAddEmulated() => OpenAddEmulated();

        void IShellHost.OpenPanel(PadPanel panel) => Push(panel);

        void IShellHost.Confirm(PanelSide side, string question, string yes, Action action) => Confirm(side, question, yes, action);

        void IShellHost.ShowToast(string text, int ms, bool spinner) => ShowToast(text, spinner, ms);

        void IShellHost.OpenStorageToFreeSpace() => OpenStorageToFreeSpace();

        int IShellHost.HeroCursor(ISurface surface) => _zone == Zone.Hero && ShowingTab == surface ? _zoneIndex : -1;

        bool IShellHost.StripHasCursor(ISurface surface) => _zone == Zone.Strip && ShowingTab == surface;

        void IShellHost.SelectHero(int index) => SetZone(Zone.Hero, index);

        void IShellHost.SelectStrip(int index) => SetZone(Zone.Strip, index);

        void IShellHost.SelectContent() => SetZone(Zone.Content);

        void IShellHost.OpenLibrary() => ShowTab(_librarySurface);

        void IShellHost.OpenOptions() => OpenOptions();

        Task IShellHost.ResumeSuspendedAsync(Game game) => _resume.ResumeSuspendedAsync(game);

        void IShellHost.Rebuild() => Rebuild();

        void IShellHost.OpenOverlay(ISurface overlay) => _surfaces.Push(overlay);

        void IShellHost.CloseOverlay(ISurface overlay) => _surfaces.Remove(overlay);

        // The tab names are the same strings the page's Back button names its tab by.
        string IShellHost.BackLabel => _catalogBehindGame != null ? L10n.Get("Back") : _tabs[TabPlace(ShowingTab)].Value.Label;

        void IShellHost.PageClosed(bool back) => FinishCatalogGame(back);

        bool IShellHost.Launching => _launch.Launching;

        void IShellHost.Launch() => _launch.Launch();

        void IShellHost.LoadingScreenInput(PadButton button) => _launch.HandleInput(button);

        void IShellHost.ClosePanel() => Pop();

        Task IShellHost.GetStoreItemAsync(StoreItem item) => GetStoreItemAsync(item);

        void IShellHost.OpenPhoneCheckout(string checkout) => _livingRoom.OpenPhoneCheckout(checkout);

        void IShellHost.OpenSettingsPage(PadPanel page, string name) => PushSettingsPage(page, name);

        void IShellHost.CloseAllPanels() => CloseAllPanels();

        void IShellHost.RefreshGamePage() => _gamePage.Refresh();

        void IShellHost.FocusShell() => Focus(FocusState.Programmatic);

        void IShellHost.HandleKey(object sender, KeyRoutedEventArgs e) => OnKeyDown(sender, e);

        void IShellHost.GoTo(string where) => GoTo(where);

        void IShellHost.ShowResumeTransition(Game game) => _resume.Show(game);

        void IShellHost.HideResumeTransition(int delayMs) => _resume.Hide(delayMs);

        TimeSpan IShellHost.ResumeTransitionTime => ResumeTransition.Time;

        void IShellHost.ExitToDesktop() => ExitToDesktopRequested?.Invoke(this, EventArgs.Empty);

        void IShellHost.OpenSettings() => OpenSettings();

        void IShellHost.OpenControllerMap(Game? game) => OpenControllerMap(game);

        bool IShellHost.TriggersAdjustable => TriggersAdjustable;

        (int Left, int Right) IShellHost.TriggerPoints(Game? game) => TriggerPoints(game);

        string IShellHost.TriggerValue(Game? game, bool left) => TriggerValue(game, left);

        void IShellHost.AdjustTrigger(Game? game, bool left, int step) => AdjustTrigger(game, left, step);

        void IShellHost.RunFpsSetup() => RunFpsSetup();

        bool IShellHost.ShellVisible => Visibility == Visibility.Visible;

        FrameworkElement? IShellHost.TopPanel => _panels.Count > 0 ? _panels[^1] : null;

        bool IShellHost.ButtonHeld(PadButton button) => _input.IsHeld(button);

        bool IShellHost.IsTabVisible(string id) => IsTabVisible(id);

        void IShellHost.FillLosslessScalingCard(StackPanel body, Game game, Func<string, Func<string>, Action?, Action<int>?, string?, Border> row) =>
            FillLosslessScalingCard(body, game, row);
    }
}
