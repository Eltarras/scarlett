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
    /// quick menu, a sidebar beside a game or app that keeps running, without the Game tab), its tabs in order and the one
    /// showing, the cursor on that tab, the Game tab's buttons (Resume, Home, Suspend, Close game), the
    /// quick tiles beside them for this device, the suspended games it offers to switch to, and the power mode LT / RT step
    /// through. The settings tabs' cards, the window the menu shows in over a game and how a press moves the cursor on
    /// screen are the view's (GameMenuSurface).
    /// </summary>
    internal sealed class GameMenuViewModel : SurfaceModel
    {
        // Data feeds
        public const string ContextFeed = "gamemenu.context", TabsFeed = "gamemenu.tabs", TabFeed = "gamemenu.tab",
            CursorFeed = "gamemenu.cursor", ActionsFeed = "gamemenu.actions", TilesFeed = "gamemenu.tiles",
            SwitchToFeed = "gamemenu.switch-to", PowerModeFeed = "gamemenu.power-mode";

        // The Game tab's buttons, as ActionsFeed lists them: each is also an action.
        public const string Resume = "gamemenu.resume", Home = "gamemenu.home", Suspend = "gamemenu.suspend", CloseGame = "gamemenu.close-game";

        // Actions
        public const string PreviousTab = "gamemenu.tab.previous", NextTab = "gamemenu.tab.next", SelectTab = "gamemenu.tab.select",
            Select = "gamemenu.select", SwitchTo = "gamemenu.switch-to.select", PowerDown = "gamemenu.power.previous",
            PowerUp = "gamemenu.power.next", Close = "gamemenu.close", FullMenu = "gamemenu.full-menu";

        /// <summary>Where the menu is open, as <see cref="ContextFeed"/> says it.</summary>
        public const string OverGameContext = "game", OverHomeContext = "home", QuickContext = "quick";

        // The quick tiles, as TilesFeed lists them (the Game tab is built from these).
        public const string PowerTile = "power", BrightnessTile = "bright", VolumeTile = "vol", OverlayTile = "ov",
            RsrTile = "rsr", Fsr4Tile = "fsr4", FrameGenTile = "afmf";
        /// <summary>The quick menu's own tile, after the others: the display's refresh rate, whose list A opens.</summary>
        public const string RefreshRateTile = "hz";

        private static readonly string[] GameButtons = { Resume, Home, Suspend, CloseGame };

        private readonly Func<IEnumerable<SuspendedGame>> _suspended;
        private readonly Func<JsonObject?> _state;
        private readonly Func<bool> _power;
        private readonly Action<string, object?> _press;
        private string _gameKey = "";

        /// <param name="suspended">The games in Quick Resume.</param>
        /// <param name="state">Command Center's state as the menu last read it (null until it has).</param>
        /// <param name="power">Scarlett controls the device's power here.</param>
        /// <param name="press">Does what a button or press does, by its ID (with the game's key for <see cref="SwitchTo"/>).</param>
        public GameMenuViewModel(Func<IEnumerable<SuspendedGame>> suspended, Func<JsonObject?> state, Func<bool> power, Action<string, object?> press)
        {
            _suspended = suspended;
            _state = state;
            _power = power;
            _press = press;

            AddFeed(ContextFeed, () => OverHome ? OverHomeContext : Quick ? QuickContext : OverGameContext);
            AddFeed(TabsFeed, () => Tabs);
            AddFeed(TabFeed, () => Tab);
            AddFeed(CursorFeed, () => Cursor);
            AddFeed(ActionsFeed, () => Actions);
            AddFeed(TilesFeed, () => Tiles);
            AddFeed(SwitchToFeed, () => !FullOverGame ? new List<SuspendedGame>() : SwitchTargets(_gameKey));
            AddFeed(PowerModeFeed, () => _state() is { } st && GameMenuState.Bool(st, "scarlett") != false ? GameMenuState.MenuMode(st) : null);

            // The quick menu has Home (its System tab's Home row) but none of the Game tab's other buttons.
            foreach (var button in GameButtons)
                AddAction(button, _ => (FullOverGame || (Quick && button == Home)) && Press(button));
            AddAction(SwitchTo, arg => FullOverGame && arg is string key && key.Length > 0 && Press(SwitchTo, key));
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
        /// Open as the quick menu (QuickMenu): a sidebar beside a game or app that keeps running, without the Game tab. A
        /// library game under it may have none (its key is empty then).
        /// </summary>
        public bool Quick { get; private set; }

        /// <summary>The quick menu offers the full menu over the game under it (its Full menu row, and Y): QuickMenu.OffersFullMenu.</summary>
        public bool OffersFullMenu { get; private set; }

        /// <summary>The full menu over a game: the Game tab and its buttons are there.</summary>
        private bool FullOverGame => !OverHome && !Quick;

        /// <summary>The tabs in order, left to right.</summary>
        public IReadOnlyList<MenuTab> Tabs { get; private set; } = ScarlettMenu.Tabs(home: false);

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

        /// <summary>The Game tab's buttons over a game, in order; none over Home or in the quick menu.</summary>
        public IReadOnlyList<string> Actions => FullOverGame ? GameButtons : Array.Empty<string>();

        /// <summary>The quick tiles the Game tab was last built with (<see cref="PickTiles"/>).</summary>
        public IReadOnlyList<string> Tiles { get; private set; } = Array.Empty<string>();

        /// <summary>
        /// LT / RT step the power mode where Scarlett controls the power: over a game, on the Game tab; in the quick menu,
        /// on Performance (its Power tile).
        /// </summary>
        public bool TriggersStepPower => _power() && (Quick ? Tab == MenuTab.Performance : !OverHome && Tab == MenuTab.Game);

        /// <summary>The logical ID of what has the cursor: the tab and the place on it.</summary>
        public string FocusId => $"gamemenu.{Tab.ToString().ToLowerInvariant()}:{Cursor}";

        /// <summary>Opened over a game: every tab, on the Game tab.</summary>
        public void OpenOverGame(string gameKey) => Open(home: false, ScarlettMenu.Opening(home: false), gameKey);

        /// <summary>Opened over Home: no Game tab; on <paramref name="asked"/> when the menu there has it, otherwise where it opens.</summary>
        public void OpenOverHome(MenuTab? asked)
        {
            var tabs = ScarlettMenu.Tabs(home: true);
            Open(home: true, asked is MenuTab tab && tabs.Contains(tab) ? tab : ScarlettMenu.Opening(home: true), "");
        }

        /// <summary>
        /// Opened as the quick menu, over <paramref name="gameKey"/> (empty: not a library game): its tabs, on Performance.
        /// <paramref name="fullMenu"/>: it offers the full menu over that game.
        /// </summary>
        public void OpenQuick(string gameKey, bool fullMenu)
        {
            Open(home: false, QuickMenu.Opening, gameKey);
            Quick = true;
            OffersFullMenu = fullMenu;
            Tabs = QuickMenu.Tabs;
        }

        /// <summary>The tour's preview: the menu as it is over a game, on the Game tab.</summary>
        public void Preview(string gameKey) => Open(home: false, MenuTab.Game, gameKey);

        /// <summary>The menu closed: it is over neither until it opens again.</summary>
        public void Closed()
        {
            OverHome = false;
            Quick = false;
            OffersFullMenu = false;
            _gameKey = "";
        }

        /// <summary>The tab's rows were built with <paramref name="count"/> things that take the cursor: it stays where it was, within them.</summary>
        public void ItemsBuilt(int count)
        {
            ItemCount = count;
            Cursor = Math.Clamp(Cursor, 0, Math.Max(0, count - 1));
        }

        /// <summary>
        /// The quick tiles beside the Game tab's buttons, in order: Power (where Scarlett controls it), Brightness (where the
        /// device has a screen whose brightness is reported), Volume and Overlay always, then the graphics driver's RSR, FSR 4.1
        /// and AFMF where it has them. A living-room PC has neither brightness nor those (it may have any graphics card).
        /// The quick menu adds Refresh rate after them (<paramref name="refreshRate"/>): it has no Screen card to change it.
        /// </summary>
        public IReadOnlyList<string> PickTiles(GameMenuDevice device, bool refreshRate = false)
        {
            var ids = new List<string>();
            if (device.Power) ids.Add(PowerTile);
            if (device.Brightness && !device.LivingRoom) ids.Add(BrightnessTile);
            ids.Add(VolumeTile);
            ids.Add(OverlayTile);
            if (!device.LivingRoom)
            {
                if (device.Rsr) ids.Add(RsrTile);
                if (device.Fsr4) ids.Add(Fsr4Tile);
                if (device.FrameGen) ids.Add(FrameGenTile);
            }
            if (refreshRate) ids.Add(RefreshRateTile);
            Tiles = ids;
            return ids;
        }

        /// <summary>The suspended games the Game tab offers to switch to: every one but <paramref name="gameKey"/>'s, once each, the latest first.</summary>
        public List<SuspendedGame> SwitchTargets(string gameKey) =>
            _suspended().Where(x => x.Key != gameKey).GroupBy(x => x.Key).Select(x => x.First()).OrderByDescending(x => x.At).ToList();

        private void Open(bool home, MenuTab tab, string gameKey)
        {
            OverHome = home;
            Quick = false;
            OffersFullMenu = false;
            Tabs = ScarlettMenu.Tabs(home);
            Tab = tab;
            Cursor = 0;
            _gameKey = gameKey;
        }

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

    /// <summary>What the device has, for the Game tab's quick tiles (<see cref="GameMenuViewModel.PickTiles"/>).</summary>
    /// <param name="Power">Scarlett controls the device's power.</param>
    /// <param name="LivingRoom">A living-room PC.</param>
    /// <param name="Brightness">Command Center reports the screen's brightness (or hasn't reported yet).</param>
    /// <param name="Rsr">The graphics driver has Radeon Super Resolution.</param>
    /// <param name="Fsr4">The graphics driver has FSR 4.1 upscaling.</param>
    /// <param name="FrameGen">The graphics driver has frame generation (AFMF).</param>
    internal sealed record GameMenuDevice(bool Power, bool LivingRoom, bool Brightness, bool Rsr, bool Fsr4, bool FrameGen);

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
