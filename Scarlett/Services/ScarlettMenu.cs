using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>A tab of Scarlett's full-screen menu (ShellPage.GameMenu.cs).</summary>
    internal enum MenuTab { Game, Performance, Display, System, Controller }

    /// <summary>What a press of the menu button (Command Center, Legion R, View + Menu, the keyboard shortcut) does now.</summary>
    internal enum MenuRequestStep
    {
        /// <summary>Scarlett's menu is open: the press closes it (over a game, the game resumes).</summary>
        CloseMenu,
        /// <summary>A game is starting and the press came from the device's own button: wait for the game.</summary>
        Ignore,
        /// <summary>A recognized game is in front: the menu opens over it.</summary>
        OpenGameMenu,
        /// <summary>Scarlett itself is in front: the menu opens over Home, without a game.</summary>
        OpenHomeMenu,
        /// <summary>Scarlett's Command Center widget in Game Bar.</summary>
        OpenWidget,
        /// <summary>Another app is in front on a living-room PC: back to Scarlett's Home.</summary>
        ReturnHome,
    }

    /// <summary>
    /// One menu, in two contexts. Over a game it has every tab and opens on the game. Over Home (Scarlett in front, no
    /// game) there is no game to show, so it opens on System, which holds what the View button's panel used to.
    /// </summary>
    internal static class ScarlettMenu
    {
        private static readonly MenuTab[] InGameTabs = { MenuTab.Game, MenuTab.Performance, MenuTab.Display, MenuTab.System, MenuTab.Controller };
        private static readonly MenuTab[] HomeTabs = { MenuTab.Performance, MenuTab.Display, MenuTab.System, MenuTab.Controller };

        /// <summary>The tabs in order, left to right.</summary>
        public static IReadOnlyList<MenuTab> Tabs(bool home) => home ? HomeTabs : InGameTabs;

        /// <summary>The tab the menu opens on.</summary>
        public static MenuTab Opening(bool home) => home ? MenuTab.System : MenuTab.Game;

        /// <summary>The tab LB (-1) or RB (+1) moves to: round the ends, as on Home. An unknown tab starts from the first.</summary>
        public static MenuTab Next(IReadOnlyList<MenuTab> tabs, MenuTab current, int dir)
        {
            int i = -1;
            for (int t = 0; t < tabs.Count; t++) if (tabs[t] == current) { i = t; break; }
            if (i < 0) return tabs[0];
            return tabs[((i + dir) % tabs.Count + tabs.Count) % tabs.Count];
        }

        /// <summary>
        /// What a menu button press does, in this order: an open menu closes; while a game starts, a press from the
        /// device's button waits (the launch screen is up) and other presses do what they did before the menu came to
        /// Home; a recognized game in front gets the menu when the in-game menu is on; Scarlett in front gets the menu
        /// over Home, whatever the setting and the device; anything else opens the widget or, on a living-room PC, goes Home.
        /// </summary>
        /// <param name="openWidgetInLauncher">The press came from the device's Command Center button (the widget is its fallback).</param>
        public static MenuRequestStep Decide(bool menuOpen, bool gameStarting, bool inGameMenu, bool gameInFront,
            bool scarlettInFront, bool openWidgetInLauncher)
        {
            if (menuOpen) return MenuRequestStep.CloseMenu;
            if (gameStarting)
            {
                if (openWidgetInLauncher) return inGameMenu ? MenuRequestStep.Ignore : MenuRequestStep.OpenWidget;
                return scarlettInFront ? MenuRequestStep.Ignore : MenuRequestStep.ReturnHome;
            }
            if (inGameMenu && gameInFront) return MenuRequestStep.OpenGameMenu;
            if (scarlettInFront) return MenuRequestStep.OpenHomeMenu;
            return openWidgetInLauncher ? MenuRequestStep.OpenWidget : MenuRequestStep.ReturnHome;
        }
    }
}
