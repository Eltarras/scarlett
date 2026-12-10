using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Scarlett's menu's model: where it is open (over a game, with every tab; over Home, without the Game tab; or as the
    /// quick menu, shown as "Quick access": a sidebar beside a game or app that keeps running, with every tab), its tabs in
    /// order and the one showing, the cursor on that tab, the Game tab's buttons (Resume, Home, Suspend, Close game), the
    /// quick tiles for this device (beside them over a game, the Command Center tab in Quick access), the suspended games
    /// it offers to switch to, Quick access's Open now and Recent lists, and the power mode LT / RT step through. Tabs,
    /// buttons, tiles and Quick access's Game tab sections are entries with IDs and order hints (<see cref="GameMenuEntries"/>). The settings tabs' cards, the window the menu shows in over a game and
    /// how a press moves the cursor on screen are the view's (GameMenuSurface).
    /// </summary>
    internal sealed class GameMenuViewModel : SurfaceModel
    {
        // Data feeds
        public const string ContextFeed = "gamemenu.context", TabsFeed = "gamemenu.tabs", TabFeed = "gamemenu.tab",
            CursorFeed = "gamemenu.cursor", ActionsFeed = "gamemenu.actions", TilesFeed = "gamemenu.tiles",
            SwitchToFeed = "gamemenu.switch-to", PowerModeFeed = "gamemenu.power-mode",
            SectionsFeed = "gamemenu.game.sections", OpenNowFeed = "gamemenu.open-now", RecentFeed = "gamemenu.recent";

        // The Game tab's buttons, as ActionsFeed lists them: each is also an action.
        public const string Resume = "gamemenu.resume", Home = "gamemenu.home", Suspend = "gamemenu.suspend", CloseGame = "gamemenu.close-game";

        // Actions
        public const string PreviousTab = "gamemenu.tab.previous", NextTab = "gamemenu.tab.next", SelectTab = "gamemenu.tab.select",
            Select = "gamemenu.select", SwitchTo = "gamemenu.switch-to.select", PowerDown = "gamemenu.power.previous",
            PowerUp = "gamemenu.power.next", Close = "gamemenu.close", FullMenu = "gamemenu.full-menu",
            SwitchToRunning = "gamemenu.open-now.running.select", StartRecent = "gamemenu.recent.start";

        // Quick access's Game tab sections, as SectionsFeed lists them: the view draws each by its ID.
        public const string HeaderSection = "header", ActionsSection = "actions", OpenNowSection = "open", RecentSection = "recent";

        /// <summary>The most games and apps Quick access's Recent list shows.</summary>
        public const int RecentCap = 6;

        /// <summary>Where the menu is open, as <see cref="ContextFeed"/> says it.</summary>
        public const string OverGameContext = "game", OverHomeContext = "home", QuickContext = "quick";

        // The quick tiles, as TilesFeed lists them (the Game tab is built from these).
        public const string PowerTile = "power", BrightnessTile = "bright", VolumeTile = "vol", OverlayTile = "ov",
            RsrTile = "rsr", Fsr4Tile = "fsr4", FrameGenTile = "afmf";
        /// <summary>
        /// Quick access's own tiles on its Command Center tab, after the others, as the Command Center widget has them: the
        /// frame rate limit and the display's refresh rate (whose lists A opens), the game's power profile and desktop
        /// controls (which A turns on or off).
        /// </summary>
        public const string FrameLimitTile = "fps", GameProfileTile = "profile", DesktopControlsTile = "desk", RefreshRateTile = "hz";

        private readonly Func<IEnumerable<SuspendedGame>> _suspended;
        private readonly Func<JsonObject?> _state;
        private readonly Func<bool> _power;
        private readonly Action<string, object?> _press;
        private readonly Func<IEnumerable<QuickRow>> _running, _played;
        private readonly Func<string, bool> _hidden;
        private string _gameKey = "";
        private bool _frontIsApp;

        /// <param name="suspended">The games in Quick Resume.</param>
        /// <param name="state">Command Center's state as the menu last read it (null until it has).</param>
        /// <param name="power">Scarlett controls the device's power here.</param>
        /// <param name="press">Does what a button or press does, by its ID (with the game's key for <see cref="SwitchTo"/>,
        /// <see cref="SwitchToRunning"/> and <see cref="StartRecent"/>).</param>
        /// <param name="running">The library games and apps running now (not suspended), for Open now.</param>
        /// <param name="played">The library's games and apps with when each was last played, for Recent.</param>
        /// <param name="hidden">A game or app hidden in the library, by its key: Recent leaves it out.</param>
        public GameMenuViewModel(Func<IEnumerable<SuspendedGame>> suspended, Func<JsonObject?> state, Func<bool> power, Action<string, object?> press,
            Func<IEnumerable<QuickRow>>? running = null, Func<IEnumerable<QuickRow>>? played = null, Func<string, bool>? hidden = null)
        {
            _suspended = suspended;
            _state = state;
            _power = power;
            _press = press;
            _running = running ?? (() => Array.Empty<QuickRow>());
            _played = played ?? (() => Array.Empty<QuickRow>());
            _hidden = hidden ?? (_ => false);

            AddFeed(ContextFeed, () => Context);
            AddFeed(TabsFeed, () => Tabs);
            AddFeed(TabFeed, () => Tab);
            AddFeed(CursorFeed, () => Cursor);
            AddFeed(ActionsFeed, () => Actions);
            AddFeed(TilesFeed, () => Tiles);
            AddFeed(SwitchToFeed, () => OverHome ? new List<SuspendedGame>() : SwitchTargets(_gameKey));
            AddFeed(PowerModeFeed, () => _state() is { } st && GameMenuState.Bool(st, "scarlett") != false ? GameMenuState.MenuMode(st) : null);
            AddFeed(SectionsFeed, () => Sections);
            AddFeed(OpenNowFeed, () => Quick ? OpenNowRows() : new List<QuickRow>());
            AddFeed(RecentFeed, () => Quick ? RecentRows() : new List<QuickRow>());

            // Each of the Game tab's buttons does something only where it is offered (Actions): over Home none is.
            foreach (var entry in GameMenuEntries.Actions)
            {
                var button = entry.Value;
                AddAction(button, _ => Actions.Contains(button) && Press(button));
            }
            AddAction(SwitchTo, arg => !OverHome && arg is string key && key.Length > 0 && Press(SwitchTo, key));
            // Open now's running rows and Recent's rows are Quick access's only.
            AddAction(SwitchToRunning, arg => Quick && arg is string key && key.Length > 0 && key != _gameKey && Press(SwitchToRunning, key));
            AddAction(StartRecent, arg => Quick && arg is string key && key.Length > 0 && key != _gameKey && Press(StartRecent, key));
            AddAction(Close, _ => Press(Close));
            AddAction(FullMenu, _ => Quick && OffersFullMenu && Press(FullMenu));
            AddAction(PreviousTab, _ => SetTab(ScarlettMenu.Next(Tabs, Tab, -1)));
            AddAction(NextTab, _ => SetTab(ScarlettMenu.Next(Tabs, Tab, +1)));
            AddAction(SelectTab, arg => arg is MenuTab tab && Tabs.Contains(tab) && SetTab(tab));
            AddAction(Select, arg =>
            {
                if (arg is not int index || index < 0 || index >= ItemCount) return false;
                Cursor = index;
                return true;
            });
            AddAction(PowerDown, _ => TriggersStepPower && Press(PowerDown));
            AddAction(PowerUp, _ => TriggersStepPower && Press(PowerUp));
        }

        /// <summary>Open over Home, with no game: no Game tab, and power changes are the defaults.</summary>
        public bool OverHome { get; private set; }

        /// <summary>
        /// Open as the quick menu (QuickMenu, "Quick access"): a sidebar beside a game or app that keeps running. What is
        /// under it may not be a library game (its key is empty then).
        /// </summary>
        public bool Quick { get; private set; }

        /// <summary>The quick menu offers the full menu over the game under it (its Full menu row, and Y): QuickMenu.OffersFullMenu.</summary>
        public bool OffersFullMenu { get; private set; }

        /// <summary>Where it is open, as <see cref="ContextFeed"/> says it.</summary>
        public string Context => OverHome ? OverHomeContext : Quick ? QuickContext : OverGameContext;

        /// <summary>Where it is open and whether over a library game or (Quick access only) a library app: what its entries' visibility is asked about.</summary>
        public GameMenuWhere Where => new(Context, _gameKey.Length > 0 && !_frontIsApp, _gameKey.Length > 0 && _frontIsApp);

        /// <summary>The tabs in order, left to right.</summary>
        public IReadOnlyList<MenuTab> Tabs { get; private set; } = GameMenuEntries.TabsIn(OverGameContext);

        public MenuTab Tab { get; private set; }

        /// <summary>The tab's place among <see cref="Tabs"/>, or -1.</summary>
        public int TabIndex
        {
            get
            {
                for (int i = 0; i < Tabs.Count; i++) if (Tabs[i] == Tab) return i;
                return -1;
            }
        }

        /// <summary>What has the cursor on the tab: its place among the things that take it, in the order they were built.</summary>
        public int Cursor { get; private set; }

        /// <summary>How many things on the tab take the cursor (as last built).</summary>
        public int ItemCount { get; private set; }

        /// <summary>
        /// The Game tab's buttons, in order: over a game all four; in Quick access Resume and Home, and Suspend and Close
        /// game over a library game (Close only over a library app: Quick Resume holds games only); none over Home.
        /// </summary>
        public IReadOnlyList<string> Actions => GameMenuEntries.Pick(GameMenuEntries.Actions, Where);

        /// <summary>Quick access's Game tab sections, in order (none elsewhere: the full menu's Game tab is laid out on its own).</summary>
        public IReadOnlyList<string> Sections => GameMenuEntries.Pick(GameMenuEntries.Sections, Where);

        /// <summary>The quick tiles the Game tab (or Quick access's Command Center tab) was last built with (<see cref="PickTiles"/>).</summary>
        public IReadOnlyList<string> Tiles { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// LT / RT step the power mode where Scarlett controls the power: over a game, on the Game tab; in Quick access, on
        /// Command Center (the Performance tab, with the Power tile).
        /// </summary>
        public bool TriggersStepPower => _power() && (Quick ? Tab == MenuTab.Performance : !OverHome && Tab == MenuTab.Game);

        /// <summary>The logical ID of what has the cursor: the tab and the place on it.</summary>
        public string FocusId => $"gamemenu.{Tab.ToString().ToLowerInvariant()}:{Cursor}";

        /// <summary>Opened over a game: every tab, on the Game tab.</summary>
        public void OpenOverGame(string gameKey) => Open(OverGameContext, ScarlettMenu.Opening(home: false), gameKey);

        /// <summary>Opened over Home: no Game tab; on <paramref name="asked"/> when the menu there has it, otherwise where it opens.</summary>
        public void OpenOverHome(MenuTab? asked)
        {
            Open(OverHomeContext, ScarlettMenu.Opening(home: true), "");
            if (asked is MenuTab tab && Tabs.Contains(tab)) Tab = tab;
        }

        /// <summary>
        /// Opened as the quick menu (Quick access), over <paramref name="gameKey"/> (empty: not in the library): its tabs,
        /// on <see cref="QuickMenu.Opening"/> (the Game tab, the cursor on Resume). <paramref name="fullMenu"/>: it offers
        /// the full menu over that game. <paramref name="app"/>: the key is a library app's, not a game's.
        /// </summary>
        public void OpenQuick(string gameKey, bool fullMenu, bool app = false)
        {
            Open(QuickContext, QuickMenu.Opening, gameKey);
            _frontIsApp = app && gameKey.Length > 0; // after Open, which starts over a game
            OffersFullMenu = fullMenu;
        }

        /// <summary>The tour's preview: the menu as it is over a game, on the Game tab.</summary>
        public void Preview(string gameKey) => Open(OverGameContext, MenuTab.Game, gameKey);

        /// <summary>The menu closed: it is over neither until it opens again.</summary>
        public void Closed()
        {
            OverHome = false;
            Quick = false;
            OffersFullMenu = false;
            _gameKey = "";
            _frontIsApp = false;
        }

        /// <summary>The tab's rows were built with <paramref name="count"/> things that take the cursor: it stays where it was, within them.</summary>
        public void ItemsBuilt(int count)
        {
            ItemCount = count;
            Cursor = Math.Clamp(Cursor, 0, Math.Max(0, count - 1));
        }

        /// <summary>
        /// The quick tiles, in order (<see cref="TilesFor"/>), kept as the ones the tab was built with.
        /// <paramref name="quick"/>: for Quick access's Command Center tab, which has the widget's tiles too.
        /// </summary>
        public IReadOnlyList<string> PickTiles(GameMenuDevice device, bool quick = false)
        {
            var ids = TilesFor(device, quick);
            Tiles = ids;
            return ids;
        }

        /// <summary>
        /// The quick tiles for <paramref name="device"/>, in order: Power (where Scarlett controls it), Brightness (where
        /// the device has a screen whose brightness is reported), Volume and Overlay always, then the graphics driver's
        /// RSR, FSR 4.1 and AFMF where it has them. A living-room PC has neither brightness nor those (it may have any
        /// graphics card). Quick access's Command Center tab (<paramref name="quick"/>) adds, as the widget has them, the
        /// frame rate limit and the game profile (where Scarlett controls the power and they apply), desktop controls
        /// (while there is an app or game to turn them on for) and the refresh rate (it has no Screen card).
        /// </summary>
        public static IReadOnlyList<string> TilesFor(GameMenuDevice device, bool quick) =>
            GameMenuEntries.Pick(GameMenuEntries.Tiles, new GameMenuTileContext(device, quick));

        /// <summary>The suspended games the Game tab offers to switch to: every one but <paramref name="gameKey"/>'s, once each, the latest first.</summary>
        public List<SuspendedGame> SwitchTargets(string gameKey) =>
            _suspended().Where(x => x.Key != gameKey).GroupBy(x => x.Key).Select(x => x.First()).OrderByDescending(x => x.At).ToList();

        /// <summary>Quick access's Open now list as the feeds give it now (<see cref="OpenNow"/>), without what is in front.</summary>
        public List<QuickRow> OpenNowRows() => OpenNow(_running(), _suspended(), _gameKey);

        /// <summary>Quick access's Recent list as the feeds give it now (<see cref="Recent"/>).</summary>
        public List<QuickRow> RecentRows()
        {
            var suspended = _suspended().ToList();
            var open = _running().Select(r => r.Id).Concat(suspended.Select(s => s.Key));
            return Recent(_played(), _hidden, open, _gameKey);
        }

        /// <summary>
        /// What is open now, for Quick access's Open now list: the <paramref name="running"/> games and apps (by name),
        /// then the <paramref name="suspended"/> games (latest suspended first), each once, without <paramref name="front"/>
        /// (what Quick access is over: it is the header). A game both running and suspended is the suspended one.
        /// </summary>
        public static List<QuickRow> OpenNow(IEnumerable<QuickRow> running, IEnumerable<SuspendedGame> suspended, string front)
        {
            var frozen = suspended.Where(s => s.Key.Length > 0 && s.Key != front).GroupBy(s => s.Key).Select(g => g.OrderByDescending(s => s.At).First())
                .OrderByDescending(s => s.At).ToList();
            var frozenKeys = frozen.Select(s => s.Key).ToHashSet();
            var rows = running.Where(r => r.Id.Length > 0 && r.Id != front && !frozenKeys.Contains(r.Id)).DistinctBy(r => r.Id)
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(r => r with { State = QuickRowState.Running })
                .ToList();
            rows.AddRange(frozen.Select(s => new QuickRow(s.Key, s.Name, QuickRowKind.Game, QuickRowState.Suspended, s.At)));
            return rows;
        }

        /// <summary>
        /// What was played recently and isn't open, for Quick access's Recent list: of <paramref name="played"/> (games
        /// and apps with when each was last played), those played at all, not hidden, not <paramref name="open"/> (running
        /// or suspended) and not <paramref name="front"/>, newest first, at most <paramref name="cap"/>.
        /// </summary>
        public static List<QuickRow> Recent(IEnumerable<QuickRow> played, Func<string, bool> hidden, IEnumerable<string> open, string front, int cap = RecentCap)
        {
            var openKeys = open.ToHashSet();
            return played.Where(r => r.At != null && r.Id.Length > 0 && r.Id != front && !openKeys.Contains(r.Id) && !hidden(r.Id))
                .DistinctBy(r => r.Id)
                .OrderByDescending(r => r.At)
                .Take(Math.Max(0, cap))
                .Select(r => r with { State = QuickRowState.None })
                .ToList();
        }

        private void Open(string context, MenuTab tab, string gameKey)
        {
            OverHome = context == OverHomeContext;
            Quick = context == QuickContext;
            OffersFullMenu = false;
            _gameKey = gameKey;
            _frontIsApp = false;
            Tabs = GameMenuEntries.Pick(GameMenuEntries.Tabs, Where);
            Tab = TabToOpen(Tabs, tab);
            Cursor = 0;
        }

        /// <summary>
        /// The tab to open on: <paramref name="asked"/> when it is among <paramref name="tabs"/>, otherwise the first of
        /// them, so a context that leaves out the tab it would open on (a theme's or a plugin's tabs, later) still opens
        /// on one it has.
        /// </summary>
        public static MenuTab TabToOpen(IReadOnlyList<MenuTab> tabs, MenuTab asked) =>
            tabs.Count == 0 || tabs.Contains(asked) ? asked : tabs[0];

        private bool SetTab(MenuTab tab)
        {
            Tab = tab;
            Cursor = 0;
            return true;
        }

        private bool Press(string id, object? argument = null)
        {
            _press(id, argument);
            return true;
        }
    }

    /// <summary>What the device has, for the quick tiles (<see cref="GameMenuViewModel.PickTiles"/>).</summary>
    /// <param name="Power">Scarlett controls the device's power.</param>
    /// <param name="LivingRoom">A living-room PC.</param>
    /// <param name="Brightness">Command Center reports the screen's brightness (or hasn't reported yet).</param>
    /// <param name="Rsr">The graphics driver has Radeon Super Resolution.</param>
    /// <param name="Fsr4">The graphics driver has FSR 4.1 upscaling.</param>
    /// <param name="FrameGen">The graphics driver has frame generation (AFMF).</param>
    /// <param name="FrameLimit">The graphics driver has a frame rate limit (or Command Center hasn't reported yet).</param>
    /// <param name="GameProfile">A library game is in front whose power settings Scarlett keeps (Game profile).</param>
    /// <param name="DesktopControls">There is an app or game in front that desktop controls can be turned on or off for.</param>
    internal sealed record GameMenuDevice(bool Power, bool LivingRoom, bool Brightness, bool Rsr, bool Fsr4, bool FrameGen,
        bool FrameLimit = false, bool GameProfile = false, bool DesktopControls = false);

    /// <summary>
    /// Where the menu is open (<see cref="GameMenuViewModel.Context"/>), whether over a library game, and whether over a
    /// library app (Quick access only).
    /// </summary>
    internal sealed record GameMenuWhere(string Context, bool HasGame, bool HasApp = false);

    /// <summary>A row of Quick access's Open now and Recent lists: a game or an app.</summary>
    internal enum QuickRowKind { Game, App }

    /// <summary>What a row of Quick access's lists is: running, suspended, or neither (a Recent row).</summary>
    internal enum QuickRowState { None, Running, Suspended }

    /// <summary>
    /// One game or app in Quick access's Open now or Recent list.
    /// </summary>
    /// <param name="Id">The game's or app's library key.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Kind">A game or an app.</param>
    /// <param name="State">Running or Suspended (Open now), None (Recent).</param>
    /// <param name="At">When it was suspended (a suspended row), or last played (a Recent row); null when not known.</param>
    internal sealed record QuickRow(string Id, string Name, QuickRowKind Kind, QuickRowState State, DateTime? At);

    /// <summary>What a quick tile's visibility is asked about: the device, and whether it is for Quick access's Command Center tab.</summary>
    internal sealed record GameMenuTileContext(GameMenuDevice Device, bool Quick);

    /// <summary>
    /// One of the menu's built-in entries: a tab, a Game tab button or a quick tile. Shaped as a contribution on the
    /// contribution registry is (HostApi.Contribution): a stable ID, what it carries, an order hint (lower first, a
    /// hundred apart) and when it shows, so a contribution point (gamemenu.tile, later) can take the built-ins over as
    /// they are.
    /// </summary>
    internal sealed record GameMenuEntry<TValue, TContext>(string Id, TValue Value, int Order, Func<TContext, bool>? Visible = null)
    {
        public bool Shows(TContext context) => Visible?.Invoke(context) ?? true;
    }

    /// <summary>
    /// The menu's built-in entries, registered in this one place: its tabs (by context), the Game tab's buttons and the
    /// quick tiles, each with its ID, order hint and visibility. The view draws what <see cref="Pick"/> returns, in
    /// that order; nothing else lists them. No XAML: linked into the tests.
    /// </summary>
    internal static class GameMenuEntries
    {
        private static bool NotOverHome(GameMenuWhere w) => w.Context != GameMenuViewModel.OverHomeContext;

        /// <summary>
        /// The tabs: Game (not over Home: no game there), Performance (named Command Center in Quick access), Controller
        /// and System (power, sleep, Settings), last at the far end from the game. Their IDs are the focus ID's names.
        /// </summary>
        public static readonly IReadOnlyList<GameMenuEntry<MenuTab, GameMenuWhere>> Tabs = new GameMenuEntry<MenuTab, GameMenuWhere>[]
        {
            new("game", MenuTab.Game, 0, NotOverHome),
            new("performance", MenuTab.Performance, 100),
            new("controller", MenuTab.Controller, 200),
            new("system", MenuTab.System, 300),
        };

        /// <summary>
        /// The Game tab's buttons: Resume and Home wherever there is a Game tab; Suspend and Close game only over a library
        /// game (Quick access can be over any app); Close also over a library app (Quick access), which Quick Resume
        /// doesn't hold, so it has no Suspend.
        /// </summary>
        public static readonly IReadOnlyList<GameMenuEntry<string, GameMenuWhere>> Actions = new GameMenuEntry<string, GameMenuWhere>[]
        {
            new(GameMenuViewModel.Resume, GameMenuViewModel.Resume, 0, NotOverHome),
            new(GameMenuViewModel.Home, GameMenuViewModel.Home, 100, NotOverHome),
            new(GameMenuViewModel.Suspend, GameMenuViewModel.Suspend, 200, w => NotOverHome(w) && w.HasGame),
            new(GameMenuViewModel.CloseGame, GameMenuViewModel.CloseGame, 300, w => NotOverHome(w) && (w.HasGame || w.HasApp)),
        };

        private static bool InQuick(GameMenuWhere w) => w.Context == GameMenuViewModel.QuickContext;

        /// <summary>
        /// Quick access's Game tab sections, top to bottom: the header (what it is over), the actions, Open now (running
        /// and suspended games and apps) and Recent (played lately, not open). Only in Quick access; a list with nothing
        /// in it is left out where it is drawn.
        /// </summary>
        public static readonly IReadOnlyList<GameMenuEntry<string, GameMenuWhere>> Sections = new GameMenuEntry<string, GameMenuWhere>[]
        {
            new(GameMenuViewModel.HeaderSection, GameMenuViewModel.HeaderSection, 0, InQuick),
            new(GameMenuViewModel.ActionsSection, GameMenuViewModel.ActionsSection, 100, InQuick),
            new(GameMenuViewModel.OpenNowSection, GameMenuViewModel.OpenNowSection, 200, InQuick),
            new(GameMenuViewModel.RecentSection, GameMenuViewModel.RecentSection, 300, InQuick),
        };

        /// <summary>The quick tiles (<see cref="GameMenuViewModel.TilesFor"/> says when each shows).</summary>
        public static readonly IReadOnlyList<GameMenuEntry<string, GameMenuTileContext>> Tiles = new GameMenuEntry<string, GameMenuTileContext>[]
        {
            Tile(GameMenuViewModel.PowerTile, 0, c => c.Device.Power),
            Tile(GameMenuViewModel.BrightnessTile, 100, c => c.Device.Brightness && !c.Device.LivingRoom),
            Tile(GameMenuViewModel.VolumeTile, 200),
            Tile(GameMenuViewModel.OverlayTile, 300),
            Tile(GameMenuViewModel.RsrTile, 400, c => c.Device.Rsr && !c.Device.LivingRoom),
            Tile(GameMenuViewModel.Fsr4Tile, 500, c => c.Device.Fsr4 && !c.Device.LivingRoom),
            Tile(GameMenuViewModel.FrameGenTile, 600, c => c.Device.FrameGen && !c.Device.LivingRoom),
            // Quick access's Command Center tab only. The frame rate limit and the game profile are the full menu's
            // Performance rows, there only where Scarlett controls the power.
            Tile(GameMenuViewModel.FrameLimitTile, 700, c => c.Quick && c.Device.Power && c.Device.FrameLimit),
            Tile(GameMenuViewModel.GameProfileTile, 800, c => c.Quick && c.Device.Power && c.Device.GameProfile),
            Tile(GameMenuViewModel.DesktopControlsTile, 900, c => c.Quick && c.Device.DesktopControls),
            Tile(GameMenuViewModel.RefreshRateTile, 1000, c => c.Quick),
        };

        private static GameMenuEntry<string, GameMenuTileContext> Tile(string id, int order, Func<GameMenuTileContext, bool>? visible = null) =>
            new(id, id, order, visible);

        /// <summary>What the entries that show in <paramref name="context"/> carry, by order hint (equal hints in the order listed).</summary>
        public static IReadOnlyList<TValue> Pick<TValue, TContext>(IReadOnlyList<GameMenuEntry<TValue, TContext>> entries, TContext context) =>
            entries.Where(e => e.Shows(context)).OrderBy(e => e.Order).Select(e => e.Value).ToList();

        /// <summary>The tabs in a context (<see cref="GameMenuViewModel.OverGameContext"/> and the others), over a library game.</summary>
        public static IReadOnlyList<MenuTab> TabsIn(string context) => Pick(Tabs, new GameMenuWhere(context, true));
    }

    /// <summary>
    /// Command Center's state as the menu reads it (CommandCenterBridge.Snapshot): typed reads of its JSON, and the power
    /// mode with the limit it stands for. The menu's rows and tiles read it by these names.
    /// </summary>
    internal static class GameMenuState
    {
        // The power modes, for their names: Windows (no limit of Scarlett's) is still named when a saved setting has it,
        // but the menu offers only the others (MenuModeChoices; LT / RT step through the same, QuickModes).
        public static readonly (string Id, int Watts, string Key)[] MenuModes = { ("windows", 0, "Windows"), ("silent", 13, "Silent"), ("perf", 17, "Performance"), ("turbo", 25, "Turbo"), ("manual", -1, "Manual") };
        public static readonly (string Id, int Watts, string Key)[] MenuModeChoices = MenuModes.Where(m => m.Id != "windows").ToArray();
        public static readonly string[] QuickModes = MenuModeChoices.Select(m => m.Id).ToArray();

        public static double? Num(JsonObject? o, string key)
        {
            if (o?[key] is not JsonValue v) return null;
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            return null;
        }

        public static JsonObject Sub(JsonObject st, string key) => st[key] as JsonObject ?? (JsonObject)(st[key] = new JsonObject());
        public static bool? Bool(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        public static string? Str(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        public static JsonObject? Obj(JsonObject? o, string key) => o?[key] as JsonObject;

        public static string MenuSource(JsonObject st) => Str(st, "src") ?? "battery";

        public static bool MenuProfileOn(JsonObject st)
        {
            var g = Obj(Obj(st, "watts"), "game");
            return g != null && ((Num(g, "battery") ?? -1) >= 0 || (Num(g, "plugged") ?? -1) >= 0);
        }

        public static int MenuWatts(JsonObject st)
        {
            var w = Obj(st, "watts");
            var src = MenuSource(st);
            if (MenuProfileOn(st) && Num(Obj(w, "game"), src) is double gw && gw >= 0) return (int)gw;
            return (int)(Num(Obj(w, "default"), src) ?? 0);
        }

        public static bool MenuManual(JsonObject st)
        {
            var man = Obj(Obj(st, "watts"), "manual");
            var scope = Obj(st, "game") != null && MenuProfileOn(st) ? "game" : "default";
            return Bool(Obj(man, scope), MenuSource(st)) == true;
        }

        /// <summary>windows / silent / perf / turbo / manual — Manual is kept even when the watts match a preset.</summary>
        public static string MenuMode(JsonObject st)
        {
            int w = MenuWatts(st);
            if (w > 0 && MenuManual(st)) return "manual";
            foreach (var m in MenuModes) if (m.Watts == w) return m.Id;
            return "manual";
        }

        /// <summary>
        /// LT / RT from <paramref name="current"/>: Silent → Performance → Turbo → Manual, stopping at the ends (null: it stays).
        /// From Windows (a setting saved before the menu left it out) either way goes to Silent, the nearest.
        /// </summary>
        public static string? NextQuickMode(string current, int dir)
        {
            int i = Array.IndexOf(QuickModes, current);
            int next = i < 0 ? 0 : Math.Clamp(i + dir, 0, QuickModes.Length - 1);
            return next == i ? null : QuickModes[next];
        }
    }
}
