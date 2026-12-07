using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Windows.UI;

namespace Scarlett.Pages
{
    /// <summary>
    /// Scarlett's menu: the Command Center button opens it full screen over a running game (design C), and over Home
    /// when Scarlett itself is in front (as View does there). Games are held in place while the overlay is open. Games
    /// that cannot be frozen use Escape to pause. Tabs: Game (resume, home, close, screenshot, widget; only over a game),
    /// Performance, Display, System, Controller. Settings go through the same commands as the Game Bar widget
    /// (CommandCenterBridge).
    /// </summary>
    public sealed partial class ShellPage
    {
        private sealed class MenuItem
        {
            public Border El = null!;
            public int Row, Col;
            public Action? Activate;
            public Action<int>? Adjust;
            public Action<JsonObject>? Update;
            /// <summary>Y: close (for a suspended game's card).</summary>
            public Action? Close;
            /// <summary>X: force close (for a suspended game's card), after a confirmation.</summary>
            public SuspendedGame? Suspended;
        }

        // Names live in resources, so they are read on first use: the type can be touched before the app's resources exist.
        private static readonly Lazy<string[]> MenuTabsOnce = new(() => ScarlettMenu.Tabs(home: false).Select(MenuTabName).ToArray());
        /// <summary>The in-game menu's tab names, for previews of it (setup).</summary>
        internal static string[] MenuTabs => MenuTabsOnce.Value;

        private static string MenuTabName(MenuTab tab) => tab switch
        {
            MenuTab.Game => L10n.Get("Game"),
            MenuTab.Performance => L10n.Get("Performance"),
            MenuTab.Display => L10n.Get("Display"),
            MenuTab.System => L10n.Get("System"),
            _ => L10n.Get("Controller"),
        };
        private static readonly (string Id, int Watts, string Key)[] MenuModes = { ("windows", 0, "Windows"), ("silent", 13, "Silent"), ("perf", 17, "Performance"), ("turbo", 25, "Turbo"), ("manual", -1, "Manual") };
        private static readonly (string Id, string Key)[] MenuOverlayStyles = { ("off", "Off"), ("minimal", "Minimal"), ("row", "OverlayRow"), ("compact", "Compact"), ("full", "Full") };
        private static readonly (string Id, string Key)[] MenuOverlayPos = { ("top-left", "TopLeft"), ("top", "Top"), ("top-right", "TopRight"), ("bottom-left", "BottomLeft"), ("bottom-right", "BottomRight") };

        private bool _menuOpen;
        private Game? _menuGame;
        private IntPtr _menuHwnd;
        private bool _menuPaused;
        /// <summary>Opened over Home (Scarlett in front), with no game: no Game tab, and power changes are the defaults.</summary>
        private bool _menuHome;
        private IReadOnlyList<MenuTab> _menuTabs = ScarlettMenu.Tabs(home: false);
        private MenuTab _menuTab;
        private int _menuFocus;
        private readonly List<MenuItem> _menuItems = new();
        private JsonObject? _menuState;
        private DispatcherQueueTimer? _menuTimer;
        private TextBlock? _menuStatus;
        private TextBlock? _menuPauseLabel;
        private FontIcon? _menuPauseIcon;
        // Each tab's look, current or not (the full-screen menu's text tabs, or the sidebar's icons).
        private readonly List<Action<bool>> _menuTabMarks = new();
        private Grid? _menuBody;
        private string _menuClose = "";          // "" / ask / closing
        private DateTime _menuCloseAt;
        private Border? _menuDialog;
        private DateTime _menuLocalAt;
        // A question over the menu waiting for A / B ("force close this suspended game?", "restart the device?").
        private (string Title, string Text, string Yes, Color? YesColor, Action Confirm)? _menuAsk;
        private Border? _menuAskEl;
        private Border? _menuModeChip;
        // Gameplay clips on the Switch to cards: the highlighted card plays its clip.
        private readonly Dictionary<Border, (ImageBrush Brush, ClipSheet Sheet)> _menuSheets = new();
        private SheetPlayer? _sheetPlayer;
        private Border? _menuHud;
        private StackPanel? _menuList;              // the settings tabs' list
        private FrameworkElement? _menuCloseHint;   // "Y  Close suspended game": shown on a suspended game's card
        private DispatcherQueueTimer? _menuHudTimer;

        public bool GameMenuOpen => _menuOpen;
        internal bool HomeMenuOpen => _menuOpen && _menuHome;
        /// <summary>The menu is open over a game (not over Home): the game's controller setup and Lossless Scaling wait.</summary>
        internal bool GameMenuOverGame => _menuOpen && !_menuHome;
        /// <summary>The game under the menu, when it is open over a game.</summary>
        internal Game? GameMenuGame => GameMenuOverGame ? _menuGame : null;

        // Dropdown (resolution, refresh rate…): a list over the menu; Up / Down, A picks, B closes.
        private List<(string Label, bool Current, Action Pick)>? _picker;
        private int _pickerIndex;
        private Border? _pickerEl;
        private StackPanel? _pickerList;
        private Action? _pickerDismissed;

        private void OpenPicker(string title, List<(string Label, bool Current, Action Pick)> options, Action? dismissed = null)
        {
            if (options.Count == 0) return;
            _picker = options;
            _pickerDismissed = dismissed;
            _pickerIndex = Math.Max(0, options.FindIndex(o => o.Current));
            _pickerList = new StackPanel { Spacing = 4 };
            var panel = new StackPanel { Spacing = 14 };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
            // The list takes what the screen leaves after the title, the hints and a margin.
            double room = GameMenuOverlay.ActualHeight > 0 ? GameMenuOverlay.ActualHeight - 160 : 560;
            panel.Children.Add(new ScrollViewer { Content = _pickerList, MaxHeight = Math.Clamp(room, 120, 560), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, HorizontalAlignment = HorizontalAlignment.Right, Children = {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { KeyGlyph("A"), new TextBlock { Text = L10n.Get("Choose"), FontSize = 14, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), VerticalAlignment = VerticalAlignment.Center } } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { KeyGlyph("B"), new TextBlock { Text = L10n.Get("Cancel"), FontSize = 14, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), VerticalAlignment = VerticalAlignment.Center } } } } });
            var box = new Border
            {
                Background = Brush(0xFF, 0x23, 0x26, 0x25), BorderBrush = Brush(0x1A, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16), Padding = _menuSidebar != null ? new Thickness(20, 18, 20, 16) : new Thickness(26, 22, 26, 20),
                VerticalAlignment = VerticalAlignment.Center, Child = panel,
            };
            PlaceOverMenu(box, 520);
            var scrim = MenuScrim();
            scrim.Tapped += (_, e) => { if (ReferenceEquals(e.OriginalSource, scrim)) ClosePicker(); };
            scrim.Children.Add(box);
            _pickerEl = new Border { Child = scrim };
            GameMenuOverlay.Children.Add(_pickerEl);
            DrawPicker();
            UiSound.Play(ElementSoundKind.Show);
        }

        private void DrawPicker()
        {
            if (_picker == null || _pickerList == null) return;
            _pickerList.Children.Clear();
            for (int i = 0; i < _picker.Count; i++)
            {
                var o = _picker[i];
                bool focus = i == _pickerIndex;
                var g = new Grid();
                g.Children.Add(new TextBlock { Text = o.Label, FontSize = 17, FontWeight = o.Current ? FontWeights.Bold : FontWeights.Normal, Foreground = focus ? Brush(0xFF, 0x11, 0x11, 0x11) : Brush(0xFF, 0xEC, 0xEE, 0xED) });
                if (o.Current) g.Children.Add(new FontIcon { Glyph = "\uE73E", FontSize = 16, HorizontalAlignment = HorizontalAlignment.Right, Foreground = focus ? Brush(0xFF, 0x11, 0x11, 0x11) : Brush(0xFF, 0x84, 0xE0, 0x8C) });
                var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 11, 16, 11), Background = focus ? Brush(0xFF, 0xFF, 0xFF, 0xFF) : Brush(0x0F, 0xFF, 0xFF, 0xFF), Child = g };
                int idx = i;
                row.Tapped += (_, _) => { _pickerIndex = idx; PickerInput(PadButton.A); };
                _pickerList.Children.Add(row);
                if (focus) row.Loaded += (_, _) => row.StartBringIntoView();
            }
        }

        private void ClosePicker(bool dismissed = true)
        {
            if (_pickerEl != null) GameMenuOverlay.Children.Remove(_pickerEl);
            _picker = null; _pickerEl = null; _pickerList = null;
            var onDismiss = _pickerDismissed;
            _pickerDismissed = null;
            if (dismissed) onDismiss?.Invoke();
        }

        private void PickerInput(PadButton b)
        {
            if (_picker == null) return;
            switch (b)
            {
                case PadButton.Up when _pickerIndex > 0: _pickerIndex--; DrawPicker(); UiSound.Play(ElementSoundKind.Focus); break;
                case PadButton.Down when _pickerIndex < _picker.Count - 1: _pickerIndex++; DrawPicker(); UiSound.Play(ElementSoundKind.Focus); break;
                case PadButton.A: { var pick = _picker[_pickerIndex].Pick; ClosePicker(dismissed: false); pick(); UiSound.Play(ElementSoundKind.Invoke); break; }
                case PadButton.B: ClosePicker(); UiSound.Play(ElementSoundKind.GoBack); break;
            }
        }

        private readonly Grid GameMenuOverlay = new()
        {
            Background = new SolidColorBrush(Colors.Transparent),
            RequestedTheme = ElementTheme.Dark,
            IsTabStop = true,
        };
        private GameSurfaceWindow? _menuWindow;
        private bool _menuInShell;
        private Grid? _menuVisuals;
        private IDisposable? _menuFreeze;
        private bool _menuResuming;
        private static readonly TimeSpan MenuFade = TimeSpan.FromMilliseconds(200);

        // The game behind the in-game menu, to tune on the device: enough for the buttons and text to stand out, not so
        // much that the game seems hidden. The blur radius is in pixels of the half-size copy (MenuBackdrop), so about
        // twice that on screen; three box passes make it close to a Gaussian. The darkening is black over the whole
        // game, then a little more toward the left edge (behind the text column) and the bottom edge (the footer).
        private const int MenuBlurRadius = 2;
        private const byte MenuGameDarken = 0x5C;   // ≈ 36 % over everything
        private const byte MenuTextShade = 0x73;    // ≈ 45 % more at the left edge, a third of that midway, none past three quarters
        private const byte MenuFooterShade = 0x80;  // ≈ 50 % more at the bottom edge, fading out a third of the way up
        /// <summary>The recorded frame used when no copy could be taken is a quarter size already: it needs less blur.</summary>
        private const int MenuRecordedBlurRadius = 1;

        private MenuBackdrop? _menuCapture;   // the copy of the game taken as the menu opened
        private Image? _menuBackdrop;          // where it shows, behind the menu

        internal void OpenGameMenu(Game g, IntPtr hwnd, bool paused, bool allowFreeze, bool preferKeyboard, MenuBackdrop? backdrop = null)
        {
            HideWelcomeTour();
            CloseAllPanels();
            _menuCapture = backdrop;
            _menuGame = g;
            _menuHwnd = hwnd;
            _menuPaused = paused;
            _menuHome = false;
            _menuTabs = ScarlettMenu.Tabs(home: false);
            _menuTab = ScarlettMenu.Opening(home: false);
            _menuFocus = 0;
            _menuClose = "";
            _menuState = null;
            _menuOpen = true;
            GameControllerMapping.MenuContextChanged();
            RefreshPresentation();
            ClipRecorder.MenuOver = true; // the menu is drawn over the game, which stays in front
            try
            {
                BuildGameMenu();
                // Leave the game selected in Xbox mode so the shell keeps presenting it.
                if (preferKeyboard || !allowFreeze || !TryShowMenuOverGame(hwnd))
                {
                    ShowMenuInShell();
                }
                _ = PresentMenuAsync(_menuVisuals!, hwnd, allowFreeze);
                _menuTimer ??= CreateMenuTimer();
                _menuTimer.Start();
                RefreshMenuState();
                UiSound.Play(ElementSoundKind.Show);
                DebugLogger.Log($"[GameMenu] opened for {g.Name} (paused={paused})");
            }
            catch
            {
                HideGameMenu();
                throw;
            }
        }

        /// <summary>
        /// The menu over Home, with no game: View or the header's power button, and the Command Center button while
        /// Scarlett is in front. Home stays visible, dimmed, behind it; nothing is paused or frozen. Opens on System
        /// unless a tab is asked for.
        /// </summary>
        internal void OpenHomeMenu(MenuTab? tab = null)
        {
            if (!_shellActive || _tourMenuShowing) return;
            // The tour holds most presses back, so the menu would trap them: it opens only at the stop that teaches it.
            if (TourActive && CurrentTourStop != TourStop.System) return;
            if (_menuOpen)
            {
                if (_menuHome && tab is MenuTab open && _menuTabs.Contains(open) && open != _menuTab) SetMenuTab(open);
                return;
            }
            CloseAllPanels(); // panels take presses before the menu
            _menuGame = null;
            _menuHwnd = IntPtr.Zero;
            _menuPaused = false;
            _menuHome = true;
            _menuTabs = ScarlettMenu.Tabs(home: true);
            _menuTab = tab is MenuTab asked && _menuTabs.Contains(asked) ? asked : ScarlettMenu.Opening(home: true);
            _menuFocus = 0;
            _menuClose = "";
            _menuState = null;
            _homeMenuClosing = null;
            _menuOpen = true;
            GameControllerMapping.MenuContextChanged();
            try
            {
                BuildGameMenu();
                ShowHomeMenuInShell();
                _ = PresentMenuAsync(_menuVisuals!, IntPtr.Zero, allowFreeze: false);
                _menuTimer ??= CreateMenuTimer();
                _menuTimer.Start();
                RefreshMenuState();
                UiSound.Play(ElementSoundKind.Show);
                DebugLogger.Log($"[GameMenu] opened over Home on {_menuTab}");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[GameMenu] opening over Home failed: {ex}");
                HideGameMenu();
            }
        }

        /// <summary>View at Home: open the menu, or close it if it is open over Home.</summary>
        internal void ToggleHomeMenu()
        {
            if (HomeMenuOpen) CloseHomeMenu();
            else if (!_menuOpen) OpenHomeMenu();
        }

        // The Home menu fading out: presses wait for it, and only this menu is closed once the fade ends.
        private Grid? _homeMenuClosing;

        /// <summary>Close the menu over Home: it fades out and Home has the focus again. No game comes to the front.</summary>
        private async void CloseHomeMenu()
        {
            var visuals = _menuVisuals;
            if (!HomeMenuOpen || visuals == null || _homeMenuClosing == visuals) return;
            _homeMenuClosing = visuals;
            try
            {
                visuals.Opacity = 0;
                if (_menuSidebar != null) _menuSidebar.Translation = new System.Numerics.Vector3(-(float)_menuSidebarWidth, 0, 0);
                UiSound.Play(ElementSoundKind.Hide);
                await Task.Delay(SidebarSlide);
                if (HomeMenuOpen && _menuVisuals == visuals) HideGameMenu();
            }
            catch (Exception ex) { DebugLogger.Log($"[GameMenu] closing over Home failed: {ex.Message}"); }
            finally { if (_homeMenuClosing == visuals) _homeMenuClosing = null; }
        }

        /// <summary>
        /// Over Home the menu is a sidebar in Scarlett's window, below the tour so the tour can talk about it. Its light dim
        /// over the rest of Home is part of the menu's visuals (BuildHomeSidebar), so it fades in with the sidebar.
        /// </summary>
        private void ShowHomeMenuInShell()
        {
            if (_menuWindow != null)
            {
                _menuWindow.Hide();
                _menuWindow.Content = null; // it may still hold the overlay from the last time over a game
            }
            _menuInShell = true;
            RefreshPresentation();
            GameMenuOverlay.Background = Brush(0, 0, 0, 0);
            GameMenuOverlay.Children.Remove(Toast);
            if (!Root.Children.Contains(Toast)) Root.Children.Add(Toast);
            int below = Root.Children.IndexOf(WelcomeTour);
            Root.Children.Insert(below >= 0 ? below : Root.Children.Count, GameMenuOverlay);
            PlaceToast(overSidebar: true);
            GameMenuOverlay.Focus(FocusState.Programmatic);
        }

        /// <summary>Toasts from the sidebar's rows show over the sidebar, not in the middle of Home; elsewhere they are centred.</summary>
        private void PlaceToast(bool overSidebar)
        {
            var content = (FrameworkElement)ToastText.Parent;
            if (overSidebar)
            {
                Toast.HorizontalAlignment = HorizontalAlignment.Left;
                Toast.Margin = new Thickness(SidebarInset, 0, 0, 0);
                Toast.Width = _menuSidebarWidth - 2 * SidebarInset;
                content.HorizontalAlignment = HorizontalAlignment.Center;
                ToastText.TextWrapping = TextWrapping.WrapWholeWords;
                ToastText.MaxWidth = Math.Max(120, Toast.Width - 100); // the toast's padding and its spinner
            }
            else
            {
                Toast.HorizontalAlignment = HorizontalAlignment.Center;
                Toast.Margin = new Thickness(0);
                Toast.Width = double.NaN;
                content.HorizontalAlignment = HorizontalAlignment.Stretch;
                ToastText.TextWrapping = TextWrapping.NoWrap;
                ToastText.MaxWidth = double.PositiveInfinity;
            }
        }

        private bool TryShowMenuOverGame(IntPtr hwnd)
        {
            try
            {
                if (_menuWindow == null)
                {
                    _menuWindow = new GameSurfaceWindow();
                    GameMenuOverlay.KeyDown += OnMenuKeyDown;
                }
                Root.Children.Remove(Toast);
                GameMenuOverlay.Children.Add(Toast);
                _menuWindow.Content = GameMenuOverlay;
                _menuWindow.ShowOver(hwnd);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[GameMenu] overlay host unavailable: {ex.Message}");
                return false;
            }
        }

        private async Task PresentMenuAsync(Grid visuals, IntPtr gameWindow, bool allowFreeze)
        {
            await Task.Delay(75);
            if (_menuVisuals != visuals || _menuResuming) return;
            if (!_menuInShell)
            {
                bool visible = _menuWindow?.IsOnScreen == true && visuals.ActualWidth > 0;
                DebugLogger.Log($"[GameMenu] native overlay visible={visible} width={visuals.ActualWidth:0}");
                if (visible && GameSession.IsForeground(gameWindow))
                    _menuFreeze = GameSession.TryFreezeWindow(gameWindow);
                if (_menuFreeze == null)
                {
                    ShowMenuInShell();
                    await Task.Delay(125);
                    if (_menuVisuals != visuals || _menuResuming) return;
                }
                else
                {
                    RefreshPresentation();
                }
            }
            if (allowFreeze && MenuOwnsFocus)
                _menuFreeze ??= GameSession.TryFreezeWindow(gameWindow);
            RefreshMenuPauseStatus();
            visuals.Opacity = 1;
            if (_menuSidebar != null) _menuSidebar.Translation = System.Numerics.Vector3.Zero; // slides in from the left
            DebugLogger.Log($"[GameMenu] host={(_menuInShell ? "shell" : "overlay")}, frozen={_menuFreeze != null}");
        }

        private bool MenuGamePaused => _tourMenuShowing || _menuPaused || _menuFreeze != null;

        private void RefreshMenuPauseStatus()
        {
            if (_menuPauseIcon != null) _menuPauseIcon.Glyph = MenuGamePaused ? "\uE769" : "\uE768";
            if (_menuPauseLabel != null) _menuPauseLabel.Text = MenuGamePaused ? L10n.Get("Paused") : L10n.Get("Running");
            ApplyMenuState();
        }

        private bool MenuOwnsFocus => _menuInShell
            ? GameSession.IsForeground(App.MainHwnd)
            : _menuWindow?.IsOnScreen == true && GameSession.IsForeground(_menuHwnd);

        private void OnMenuKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!_menuInShell) OnKeyDown(sender, e);
        }

        private void ShowMenuInShell()
        {
            if (_menuWindow != null)
            {
                _menuWindow.Hide();
                _menuWindow.Content = null;
            }
            _menuInShell = true;
            RefreshPresentation();
            GameMenuOverlay.Background = Brush(0xFF, 0x0D, 0x0F, 0x0E);
            GameMenuOverlay.Children.Remove(Toast);
            Root.Children.Remove(Toast);
            Root.Children.Add(GameMenuOverlay);
            Root.Children.Add(Toast);
            LaunchMonitor.BringToFront(App.MainHwnd);
            if (!GameSession.IsForeground(App.MainHwnd)) App.ForceForeground();
            GameMenuOverlay.Focus(FocusState.Programmatic);
        }

        internal void CloseGameMenuWindow()
        {
            if (_menuOpen) HideGameMenu();
            _menuWindow?.Dispose();
            _menuWindow = null;
        }

        private DispatcherQueueTimer CreateMenuTimer()
        {
            var t = DispatcherQueue.CreateTimer();
            t.Interval = TimeSpan.FromSeconds(1);
            t.Tick += (_, _) =>
            {
                if (_menuFreeze != null && !MenuOwnsFocus && !_menuResuming)
                {
                    _pausedKey = _menuPaused ? _menuGame?.Key : null;
                    HideGameMenu();
                    return;
                }
                RefreshMenuState();
                MenuCloseTick();
            };
            return t;
        }

        private void HideGameMenu()
        {
            bool home = _menuHome;
            if (!home)
            {
                ClipRecorder.MenuOver = false;
                OverlayService.HideForMenu(false);
            }
            if (_menuInShell)
            {
                Root.Children.Remove(GameMenuOverlay);
                GameMenuOverlay.Background = Brush(0, 0, 0, 0);
                _menuInShell = false;
            }
            else
            {
                _menuWindow?.Hide();
            }
            ThawMenuGame();
            StopClip();
            CloseAllPanels();
            ClosePicker();
            _menuOpen = false;
            _menuHome = false;
            _menuAsk = null;
            _menuAskEl = null;
            GameControllerMapping.MenuContextChanged();
            RefreshPresentation();
            _menuTimer?.Stop();
            GameMenuOverlay.Children.Remove(Toast);
            if (!Root.Children.Contains(Toast)) Root.Children.Add(Toast);
            GameMenuOverlay.Children.Clear();
            _menuVisuals = null;
            _menuItems.Clear();
            // The copy of the game is a few MB: let it go with the menu.
            if (_menuBackdrop != null) _menuBackdrop.Source = null;
            _menuBackdrop = null;
            _menuCapture = null;
            _menuSidebar = null;
            if (home)
            {
                PlaceToast(overSidebar: false);
                Focus(FocusState.Programmatic); // back to Home, where the menu was opened
            }
        }

        private void ThawMenuGame()
        {
            _menuFreeze?.Dispose();
            _menuFreeze = null;
        }

        private string? SuspendMenuGame(Game game)
        {
            bool wasFrozen = _menuFreeze != null;
            ThawMenuGame();
            var error = QuickResume.Suspend(game, _menuPaused);
            if (error != null && wasFrozen) _menuFreeze = GameSession.TryFreezeWindow(_menuHwnd);
            return error;
        }

        /// <summary>Back to the game: give it the screen again and unpause it.</summary>
        public async void ResumeFromMenu(bool unpause = true)
        {
            if (HomeMenuOpen) { CloseHomeMenu(); return; } // no game to go back to
            if (!_menuOpen || _menuResuming) return;
            _menuResuming = true;
            try
            {
                var hwnd = _menuHwnd;
                bool press = unpause && _menuPaused;
                if (unpause && _menuVisuals != null)
                {
                    _menuVisuals.Opacity = 0;
                    await Task.Delay(MenuFade);
                }
                if (!_menuOpen) return;
                if (!LaunchMonitor.IsAlive(hwnd) && _menuGame != null) hwnd = GameSession.MainWindow(_menuGame);
                if (_menuInShell && hwnd != IntPtr.Zero)
                {
                    ThawMenuGame();
                    LaunchMonitor.BringToFront(hwnd);
                }
                HideGameMenu();
                if (hwnd == IntPtr.Zero) return;
                LaunchMonitor.BringToFront(hwnd);
                if (press)
                {
                    await Task.Delay(150);
                    if (GameSession.IsForeground(hwnd)) await Task.Run(() => GameSession.TapKey(GameSession.VkEscape));
                }
            }
            finally { _menuResuming = false; }
        }

        private void MenuGoHome()
        {
            _pausedKey = _menuPaused ? _menuGame?.Key : null; // Return to game presses Esc again
            ReturnHomeFromGameMenu();
        }

        private void ReturnHomeFromGameMenu()
        {
            HideGameMenu();
            GoTo("home");
            LaunchMonitor.BringToFront(App.MainHwnd);
            if (!GameSession.IsForeground(App.MainHwnd)) App.ForceForeground();
        }

        private void MenuScreenshot()
        {
            ResumeFromMenu();
            _ = Task.Delay(700).ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
                CommandCenterBridge.Run(new JsonObject { ["t"] = "action", ["name"] = "screenshot" })));
        }

        /// <summary>Suspend: the game stays paused, is frozen and paged out, and Scarlett goes to Home.</summary>
        private void MenuSuspend()
        {
            var g = _menuGame;
            if (g == null) return;
            var error = SuspendMenuGame(g);
            if (error != null) { ShowToast(L10n.Format("CantSuspend0", error), ms: 4500); return; }
            var freed = QuickResume.Games.FirstOrDefault(x => x.Key == g.Key)?.FreedBytes ?? 0;
            ReturnHomeFromGameMenu();
            RefreshQuickResumeUi();
            FocusLastQuickResume();
            ShowToast(freed > 0
                ? L10n.Format("0Suspended1GBOfMemoryFreed", g.Name, freed / 1073741824.0)
                : L10n.Format("0Suspended", g.Name), ms: 3500);
        }

        /// <summary>Resume another game, following the user's automatic suspension preference.</summary>
        private async void MenuSwitchTo(string key)
        {
            var g = _menuGame;
            if (g != null && !QuickResume.IsSuspended(g.Key))
            {
                if (SettingsStore.Data.AutoSuspendOnSwitch)
                {
                    var error = SuspendMenuGame(g);
                    if (error != null) { ShowToast(L10n.Format("CantSuspend0Details1", g.Name, error), ms: 4500); return; }
                }
                else if (_menuPaused) _pausedKey = g.Key;
            }
            HideGameMenu();
            var next = LibraryService.Games.FirstOrDefault(x => x.Key == key);
            if (next != null)
            {
                ShowResumeTransition(next);
                LaunchMonitor.BringToFront(App.MainHwnd);
            }
            await QuickResume.ResumeAsync(key, ResumeTransitionTime);
            HideResumeTransition(delayMs: 600);
        }

        private async Task ResumeSuspendedAsync(Game g)
        {
            CloseLaunch();
            ShowResumeTransition(g);
            var ms = await QuickResume.ResumeAsync(g.Key, ResumeTransitionTime);
            HideResumeTransition(delayMs: ms == null ? 0 : 600);
            if (ms == null) ShowToast(L10n.Format("CouldntBring0Back", g.Name));
        }

        /// <summary>Game Bar or Task View from the menu: the menu closes, the game stays paused, and Windows takes over.</summary>
        private void MenuSystemAction(string action)
        {
            ResumeFromMenu(unpause: false);
            // Once the game is back in front, so its window coming forward doesn't dismiss what just opened.
            _ = Task.Delay(300).ContinueWith(_ => DispatcherQueue.TryEnqueue(() => CommandCenterBridge.RunAction(action)));
        }

        private void MenuWidget()
        {
            ResumeFromMenu(unpause: false);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ArmouryCrateServices.WidgetUri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { DebugLogger.Log("[GameMenu] widget failed: " + ex.Message); }
        }

        /// <summary>
        /// One of Scarlett's own pages from the menu (Settings, Quick Settings…): over Home the menu closes; over a game
        /// Scarlett goes Home first, as the Home button does, and the game stays as it is.
        /// </summary>
        private void OpenFromMenu(Action open)
        {
            if (_menuHome) HideGameMenu();
            else MenuGoHome();
            open();
        }

        /// <summary>Restart or shut down, after a question over the menu. Over a game, the question says the game closes unsaved.</summary>
        private void MenuAskPower(string question, string yes, Action act)
        {
            string text = _menuHome ? "" : L10n.Format("GameClosesWithoutSaving0", _menuGame?.Name ?? "");
            AskInMenu(question, text, yes, () =>
            {
                // The menu goes first: it thaws a frozen game, which could otherwise hold Windows up as it closes apps.
                HideGameMenu();
                act();
            }, _menuHome ? null : Color.FromArgb(255, 0xEF, 0x44, 0x44));
        }

        /// <summary>
        /// Desktop mode, after a question over the menu. Scarlett leaves Xbox mode (Windows may ask to confirm) and closes;
        /// nothing closes a game, so over a game the menu first hands the game the screen, still paused, and the question
        /// says the game keeps running.
        /// </summary>
        private void MenuAskDesktopMode()
        {
            string text = _menuHome ? "" : L10n.Format("DesktopModeGameKeepsRunning0", _menuGame?.Name ?? "");
            AskInMenu(L10n.Get("SwitchToDesktopMode2"), text, L10n.Get("SwitchToDesktop"), () =>
            {
                if (_menuHome) HideGameMenu();
                else ResumeFromMenu(unpause: false);
                ExitToDesktopRequested?.Invoke(this, EventArgs.Empty);
            });
        }

        // ── Closing the game ────────────────────────────────────────────

        private void MenuAskClose()
        {
            _menuClose = "ask";
            ShowMenuDialog();
        }

        private void MenuStartClose()
        {
            if (_menuGame == null) return;
            _menuClose = "closing";
            _menuCloseAt = DateTime.UtcNow;
            ThawMenuGame();
            GameSession.RequestClose(_menuGame);
            ShowMenuDialog();
        }

        private void MenuCloseTick()
        {
            if (_menuClose != "closing" || _menuGame == null) return;
            if (!GameSession.IsRunning(_menuGame))
            {
                var name = _menuGame.Name;
                _menuClose = "";
                ReturnHomeFromGameMenu();
                ShowToast(L10n.Format("0Closed", name));
                return;
            }
            ShowMenuDialog();
        }

        private void MenuForceClose()
        {
            if (_menuGame == null) return;
            var name = _menuGame.Name;
            GameSession.ForceClose(_menuGame);
            _menuClose = "";
            ReturnHomeFromGameMenu();
            ShowToast(L10n.Format("0Closed", name));
        }

        /// <summary>The game may be showing its own "quit?" question: show it.</summary>
        private void MenuShowGame() => ResumeFromMenu(unpause: false);

        private void ShowMenuDialog()
        {
            if (_menuDialog != null) GameMenuOverlay.Children.Remove(_menuDialog);
            _menuDialog = null;
            if (_menuClose == "") return;
            bool slow = _menuClose == "closing" && DateTime.UtcNow - _menuCloseAt > TimeSpan.FromSeconds(4);
            string title = _menuClose == "ask" ? L10n.Format("Close0", _menuGame?.Name)
                : slow ? L10n.Get("StillClosing") : L10n.Format("Closing0", _menuGame?.Name);
            string text = _menuClose == "ask"
                ? L10n.Get("TheGameClosesRightAwayAnythingSince")
                : slow ? L10n.Get("TheGameHasntExitedYetItMayBeSaving")
                       : L10n.Get("WaitingForTheGameToSaveAndExit");
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 6, 0, 0) };
            if (_menuClose == "ask") { buttons.Children.Add(DialogButton("A", L10n.Get("CloseGame"), true, Color.FromArgb(255, 0xEF, 0x44, 0x44))); buttons.Children.Add(DialogButton("B", L10n.Get("Cancel"), false)); }
            else if (slow)
            {
                buttons.Children.Add(DialogButton("Y", L10n.Get("ForceClose"), true, Color.FromArgb(255, 0xEF, 0x44, 0x44)));
                buttons.Children.Add(DialogButton("X", L10n.Get("ShowGame"), false));
                buttons.Children.Add(DialogButton("B", L10n.Get("KeepWaiting"), false));
            }
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.WrapWholeWords });
            panel.Children.Add(new TextBlock { Text = text, FontSize = 15, Foreground = Brush(0xFF, 0xC4, 0xCA, 0xC6), TextWrapping = TextWrapping.WrapWholeWords, LineHeight = 22 });
            if (_menuClose == "closing") panel.Children.Add(new ProgressBar { IsIndeterminate = true, Foreground = Brush(0xFF, 0x84, 0xE0, 0x8C) });
            panel.Children.Add(buttons);
            _menuDialog = new Border
            {
                Background = Brush(0xFF, 0x23, 0x26, 0x25), BorderBrush = Brush(0x1A, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16), Padding = new Thickness(30, 26, 30, 26), Width = 620,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = panel,
            };
            var scrim = new Grid { Background = Brush(0x99, 0, 0, 0) };
            scrim.Children.Add(_menuDialog);
            _menuDialog = new Border { Child = scrim };
            GameMenuOverlay.Children.Add(_menuDialog);
        }

        /// <summary>
        /// A question over the menu: A runs <paramref name="confirm"/>, B cancels. <paramref name="text"/> may be empty;
        /// <paramref name="yesColor"/> marks a button that loses something (red), otherwise the button is white.
        /// </summary>
        private void AskInMenu(string title, string text, string yes, Action confirm, Color? yesColor = null)
        {
            _menuAsk = (title, text, yes, yesColor, confirm);
            ShowMenuAsk();
            UiSound.Play(ElementSoundKind.Show);
        }

        /// <summary>"Force close …?" for a suspended game on the Switch to shelf.</summary>
        private void AskKillSuspended(SuspendedGame entry) =>
            AskInMenu(L10n.Format("Close0", entry.Name), L10n.Get("GameClosesRightAwayAnythingSince"), L10n.Get("CloseGame"), () =>
            {
                QuickResume.ForceCloseSuspended(entry);
                ShowToast(L10n.Format("0WasClosed", entry.Name));
                FillMenuBody();
            }, Color.FromArgb(255, 0xEF, 0x44, 0x44));

        private void ShowMenuAsk()
        {
            if (_menuAskEl != null) GameMenuOverlay.Children.Remove(_menuAskEl);
            _menuAskEl = null;
            if (_menuAsk is not { } ask) return;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(DialogButton("A", ask.Yes, true, ask.YesColor));
            buttons.Children.Add(DialogButton("B", L10n.Get("Cancel"), false));
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = ask.Title, FontSize = 24, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.WrapWholeWords });
            if (ask.Text.Length > 0)
                panel.Children.Add(new TextBlock { Text = ask.Text, FontSize = 15, Foreground = Brush(0xFF, 0xC4, 0xCA, 0xC6), TextWrapping = TextWrapping.WrapWholeWords, LineHeight = 22 });
            panel.Children.Add(buttons);
            var box = new Border
            {
                Background = Brush(0xFF, 0x23, 0x26, 0x25), BorderBrush = Brush(0x1A, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16), Padding = _menuSidebar != null ? new Thickness(22, 20, 22, 20) : new Thickness(30, 26, 30, 26),
                VerticalAlignment = VerticalAlignment.Center, Child = panel,
            };
            PlaceOverMenu(box, 560);
            var scrim = MenuScrim();
            scrim.Children.Add(box);
            _menuAskEl = new Border { Child = scrim };
            GameMenuOverlay.Children.Add(_menuAskEl);
        }

        private Border DialogButton(string key, string label, bool primary, Color? color = null)
        {
            var bg = color is Color c ? new SolidColorBrush(c) : primary ? Brush(0xFF, 0xFF, 0xFF, 0xFF) : Brush(0x1A, 0xFF, 0xFF, 0xFF);
            var fg = primary && color == null ? Brush(0xFF, 0x11, 0x11, 0x11) : Brush(0xFF, 0xFF, 0xFF, 0xFF);
            return new Border
            {
                Background = bg, CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 10, 18, 10),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { KeyGlyph(key, fg), new TextBlock { Text = label, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center } } },
            };
        }

        // ── Input ───────────────────────────────────────────────────────

        private void GameMenuInput(PadButton b)
        {
            if (_menuResuming || (_homeMenuClosing != null && _homeMenuClosing == _menuVisuals)) return;
            if (_picker != null) { PickerInput(b); return; }
            if (_menuAsk is { } ask)
            {
                if (b is not (PadButton.A or PadButton.B)) return;
                _menuAsk = null;
                ShowMenuAsk();
                if (b == PadButton.A) { UiSound.Play(ElementSoundKind.Invoke); ask.Confirm(); }
                else UiSound.Play(ElementSoundKind.GoBack);
                return;
            }
            if (_menuClose == "ask")
            {
                // Close ends the game right away (asking it to quit could leave it half-closed with no window).
                if (b == PadButton.A) MenuForceClose();
                else if (b == PadButton.B) { _menuClose = ""; ShowMenuDialog(); }
                return;
            }
            if (_menuClose == "closing")
            {
                bool slow = DateTime.UtcNow - _menuCloseAt > TimeSpan.FromSeconds(4);
                if (slow && b == PadButton.Y) MenuForceClose();
                else if (slow && b == PadButton.X) { _menuClose = ""; MenuShowGame(); }
                else if (b == PadButton.B && slow) { _menuCloseAt = DateTime.UtcNow; ShowMenuDialog(); }
                return;
            }
            switch (b)
            {
                case PadButton.LT: if (PowerService.Supported) StepPowerMode(-1); return;
                case PadButton.RT: if (PowerService.Supported) StepPowerMode(+1); return;
                case PadButton.B: if (_menuHome) CloseHomeMenu(); else ResumeFromMenu(); return;
                // View closes the menu over Home, where it opened it; over a game it stays ignored.
                case PadButton.View: if (_menuHome) CloseHomeMenu(); return;
                case PadButton.LB: SetMenuTab(ScarlettMenu.Next(_menuTabs, _menuTab, -1)); return;
                case PadButton.RB: SetMenuTab(ScarlettMenu.Next(_menuTabs, _menuTab, +1)); return;
            }
            if (_menuItems.Count == 0) return;
            var cur = _menuItems[Math.Clamp(_menuFocus, 0, _menuItems.Count - 1)];
            switch (b)
            {
                case PadButton.Y when cur.Close != null:
                    cur.Close();
                    return;
                case PadButton.X when cur.Suspended != null:
                    AskKillSuspended(cur.Suspended);
                    return;
                case PadButton.A:
                    if (cur.Activate != null) cur.Activate();
                    else cur.Adjust?.Invoke(+1);
                    UiSound.Play(ElementSoundKind.Invoke);
                    return;
                case PadButton.Left or PadButton.Right:
                {
                    int dir = b == PadButton.Right ? 1 : -1;
                    if (cur.Adjust != null) { cur.Adjust(dir); UiSound.Play(ElementSoundKind.Focus); return; }
                    MoveSpatial(dir, 0);
                    return;
                }
                case PadButton.Up: MoveSpatial(0, -1); return;
                case PadButton.Down: MoveSpatial(0, 1); return;
            }
        }

        /// <summary>
        /// Move focus to the nearest item in that direction on screen (so Down always goes down, whatever
        /// the layout): candidates must lie in the direction; the score favours staying in line.
        /// </summary>
        private void MoveSpatial(int dx, int dy)
        {
            if (_menuItems.Count == 0) return;
            Windows.Foundation.Rect Bounds(Border el)
            {
                try { return el.TransformToVisual(GameMenuOverlay).TransformBounds(new Windows.Foundation.Rect(0, 0, el.ActualWidth, el.ActualHeight)); }
                catch { return new Windows.Foundation.Rect(); }
            }
            var from = Bounds(_menuItems[_menuFocus].El);
            double cx = from.X + from.Width / 2, cy = from.Y + from.Height / 2;
            int best = -1;
            double bestScore = double.MaxValue;
            for (int i = 0; i < _menuItems.Count; i++)
            {
                if (i == _menuFocus || _menuItems[i].El.ActualWidth <= 0) continue;
                var r = Bounds(_menuItems[i].El);
                double ox = r.X + r.Width / 2, oy = r.Y + r.Height / 2;
                double primary, secondary;
                if (dy != 0)
                {
                    // Must be past the current item's edge in that direction.
                    if (dy > 0 ? r.Top < from.Bottom - 4 : r.Bottom > from.Top + 4) continue;
                    primary = Math.Abs(oy - cy);
                    // Overlapping horizontally counts as "in line".
                    secondary = Math.Max(0, Math.Max(r.Left - from.Right, from.Left - r.Right));
                }
                else
                {
                    if (dx > 0 ? r.Left < from.Right - 4 : r.Right > from.Left + 4) continue;
                    primary = Math.Abs(ox - cx);
                    secondary = Math.Max(0, Math.Max(r.Top - from.Bottom, from.Top - r.Bottom));
                }
                double score = primary + secondary * 3;
                if (score < bestScore) { bestScore = score; best = i; }
            }
            if (best >= 0) MoveMenuFocus(best);
        }

        private void MoveMenuFocus(int index)
        {
            _menuFocus = index;
            UpdateMenuFocus();
            UiSound.Play(ElementSoundKind.Focus);
            var el = _menuItems[index].El;
            el.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = true });
        }

        private void UpdateMenuFocus()
        {
            for (int i = 0; i < _menuItems.Count; i++)
            {
                bool on = i == _menuFocus;
                if (_menuItems[i].El.Tag is "grow")
                {
                    _menuItems[i].El.Scale = on ? new System.Numerics.Vector3(1.12f, 1.12f, 1) : System.Numerics.Vector3.One;
                    Canvas.SetZIndex(_menuItems[i].El, on ? 1 : 0);
                }
                // White ring, or green on white buttons (a white ring wouldn't show there).
                bool white = _menuItems[i].El.Background is SolidColorBrush sb && sb.Color.R == 0xFF && sb.Color.G == 0xFF && sb.Color.A == 0xFF;
                _menuItems[i].El.BorderBrush = !on ? Brush(0, 0, 0, 0) : white ? Brush(0xFF, 0x84, 0xE0, 0x8C) : Brush(0xFF, 0xFF, 0xFF, 0xFF);
            }
            if (_menuCloseHint != null)
                _menuCloseHint.Visibility = _menuFocus >= 0 && _menuFocus < _menuItems.Count && _menuItems[_menuFocus].Close != null ? Visibility.Visible : Visibility.Collapsed;
            UpdateClip();
        }

        private void UseSheet(Border card, ClipSheet sheet)
        {
            var brush = sheet.CreateBrush();
            card.BackgroundSizing = BackgroundSizing.OuterBorderEdge; // the brush spans the whole card, so frames line up
            card.Background = brush;
            _menuSheets[card] = (brush, sheet);
        }

        /// <summary>The highlighted card plays its clip; the others show its first frame.</summary>
        private void UpdateClip()
        {
            var focused = _menuFocus >= 0 && _menuFocus < _menuItems.Count ? _menuItems[_menuFocus].El : null;
            _sheetPlayer ??= new SheetPlayer(DispatcherQueue);
            if (focused != null && _menuSheets.TryGetValue(focused, out var c)) _sheetPlayer.Play(focused, c.Brush, c.Sheet);
            else _sheetPlayer.Stop();
        }

        private void StopClip() => _sheetPlayer?.Stop();

        private void SetMenuTab(MenuTab tab)
        {
            _menuTab = tab;
            _menuFocus = 0;
            UiSound.Play(ElementSoundKind.MoveNext);
            FillMenuBody(switching: true);
        }

        // ── State ───────────────────────────────────────────────────────

        private void RefreshMenuState()
        {
            if (!_menuOpen) return;
            var started = DateTime.UtcNow;
            var visuals = _menuVisuals;
            var displayWindow = MenuDisplayWindow;
            bool home = _menuHome;
            _ = Task.Run(() =>
            {
                JsonObject st;
                try { st = CommandCenterBridge.Snapshot(displayWindow); }
                catch (Exception ex) { DebugLogger.Log("[GameMenu] state failed: " + ex.Message); return; }
                // Over Home the menu changes the defaults, never a game's own settings: the state names the game
                // Scarlett last saw in front, which may still be running (or suspended) behind Home.
                if (home)
                {
                    st.Remove("game");
                    (st["watts"] as JsonObject)?.Remove("game");
                }
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_menuOpen || _menuVisuals != visuals) return;
                    if (started < _menuLocalAt.AddMilliseconds(300)) return; // older than a change just made here
                    _menuState = st;
                    ApplyMenuState();
                });
            });
        }

        private void ApplyMenuState()
        {
            var st = _menuState;
            if (st == null) return;
            var m = st["m"] as JsonObject;
            var parts = new List<string>();
            if (Num(m, "bat") is double bat)
                parts.Add($"{bat:0}%" + (Bool(m, "charging") == true ? " ⚡" : ""));
            parts.Add(DateTime.Now.ToString(SettingsStore.Data.Clock24h ? "HH:mm" : "h:mm tt"));
            if (_menuStatus != null) _menuStatus.Text = string.Join("     ", parts);
            foreach (var i in _menuItems) i.Update?.Invoke(st);
        }

        private static double? Num(JsonObject? o, string key)
        {
            if (o?[key] is not JsonValue v) return null;
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            return null;
        }

        /// <summary>Change the menu's copy of the state right away, so repeated presses build on each other.</summary>
        private void Local(Action<JsonObject> change)
        {
            if (_menuState == null) return;
            _menuLocalAt = DateTime.UtcNow;
            try { change(_menuState); } catch { }
            ApplyMenuState();
        }

        private static JsonObject Sub(JsonObject st, string key) => st[key] as JsonObject ?? (JsonObject)(st[key] = new JsonObject());
        private static bool? Bool(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        private static string? Str(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        private static JsonObject? Obj(JsonObject? o, string key) => o?[key] as JsonObject;

        /// <summary>The window whose screen the Display tab shows and changes: the game's, or over Home, Scarlett's own.</summary>
        private IntPtr MenuDisplayWindow => _menuHwnd != IntPtr.Zero ? _menuHwnd : App.MainHwnd;

        private async void ChangeMenuDisplay(int w, int h, int hz)
        {
            if (!DeviceProfile.IsLivingRoom)
            {
                if (CommandCenterBridge.Run(new JsonObject { ["t"] = "display", ["w"] = w, ["h"] = h, ["hz"] = hz }) is { } failed)
                    ShowToast(failed);
                RefreshMenuState();
                return;
            }
            if (CommandCenterBridge.PreviewDisplayMode(MenuDisplayWindow, w, h, hz, out var finish) is { } error)
            {
                ShowToast(error);
                return;
            }

            void Finish(bool keep)
            {
                if (finish?.Invoke(keep) is { } failure) ShowToast(failure);
                finish = null;
                if (_menuOpen) ResizeMenuAfterDisplayChange();
                RefreshMenuState();
            }

            ResizeMenuAfterDisplayChange();
            OpenPicker(L10n.Get("ConfirmDisplayMode"), new()
            {
                (L10n.Get("RevertDisplayMode"), false, () => Finish(false)),
                (L10n.Get("KeepDisplayMode"), false, () => Finish(true)),
            }, () => Finish(false));
            await Task.Delay(TimeSpan.FromSeconds(15));
            if (finish != null) ClosePicker();
        }

        private void ResizeMenuAfterDisplayChange()
        {
            if (_menuInShell || _menuWindow == null || !MenuOwnsFocus) return;
            try { _menuWindow.ShowOver(_menuHwnd); }
            catch (Exception ex) { DebugLogger.Log($"[GameMenu] could not resize for display mode: {ex.Message}"); }
        }

        private string MenuSource(JsonObject st) => Str(st, "src") ?? "battery";

        private bool MenuProfileOn(JsonObject st)
        {
            var g = Obj(Obj(st, "watts"), "game");
            return g != null && ((Num(g, "battery") ?? -1) >= 0 || (Num(g, "plugged") ?? -1) >= 0);
        }

        private int MenuWatts(JsonObject st)
        {
            var w = Obj(st, "watts");
            var src = MenuSource(st);
            if (MenuProfileOn(st) && Num(Obj(w, "game"), src) is double gw && gw >= 0) return (int)gw;
            return (int)(Num(Obj(w, "default"), src) ?? 0);
        }

        private bool MenuManual(JsonObject st)
        {
            var man = Obj(Obj(st, "watts"), "manual");
            var scope = Obj(st, "game") != null && MenuProfileOn(st) ? "game" : "default";
            return Bool(Obj(man, scope), MenuSource(st)) == true;
        }

        /// <summary>windows / silent / perf / turbo / manual — Manual is kept even when the watts match a preset.</summary>
        private string MenuMode(JsonObject st)
        {
            int w = MenuWatts(st);
            if (w > 0 && MenuManual(st)) return "manual";
            foreach (var m in MenuModes) if (m.Watts == w) return m.Id;
            return "manual";
        }

        private void MenuSetWatts(int watts, bool manual)
        {
            var st = _menuState;
            if (st == null) return;
            bool game = Obj(st, "game") != null && MenuProfileOn(st);
            string scope = game ? "game" : "default", src = MenuSource(st);
            if (MenuWatts(st) == watts && (MenuMode(st) == "manual") == (manual && watts > 0)) return; // nothing changes (held at an end)
            Local(s2 =>
            {
                var w = Sub(s2, "watts");
                Sub(w, scope)[src] = watts;
                Sub(Sub(w, "manual"), scope)[src] = manual && watts > 0;
            });
            CommandCenterBridge.Run(new JsonObject { ["t"] = "watts", ["scope"] = scope, ["src"] = src, ["w"] = watts, ["manual"] = manual });
            if (_menuHome) UpdateHeroMeta(); // Home, behind the menu, shows the default limit
        }

        // ── Power mode on LT / RT ───────────────────────────────────────

        private static readonly string[] QuickModes = { "silent", "perf", "turbo", "manual" };

        private string MenuModeLabel(JsonObject st)
        {
            if (Bool(st, "scarlett") == false) return PowerService.OemSoftware;
            int w = MenuWatts(st);
            string mode = MenuMode(st);
            string name = L10n.Get(MenuModes.First(x => x.Id == mode).Key);
            return w > 0 ? $"{name}  ·  {w} W" : name;
        }

        /// <summary>LT / RT: Silent → Performance → Turbo → Manual, applied right away and saved like the Performance tab does.</summary>
        private void StepPowerMode(int dir)
        {
            var st = _menuState;
            if (st == null) return;
            if (Bool(st, "scarlett") == false)
            {
                ShowToast(PowerService.Oem(L10n.Get("ArmouryCrateControlSwitchScarlettPerformance2")), ms: 3500);
                return;
            }
            string cur = MenuMode(st);
            int i = Array.IndexOf(QuickModes, cur);
            int next = i < 0 ? (dir > 0 ? 0 : QuickModes.Length - 1) : Math.Clamp(i + dir, 0, QuickModes.Length - 1);
            if (next == i) return;
            string id = QuickModes[next];
            if (id == "manual") { int w = MenuWatts(st); MenuSetWatts(w > 0 ? w : 15, true); }
            else MenuSetWatts(MenuModes.First(x => x.Id == id).Watts, false);
            UiSound.Play(ElementSoundKind.Focus);
        }

        private void ShowPowerHud()
        {
            var st = _menuState;
            if (st == null) return;
            bool game = Obj(st, "game") != null && MenuProfileOn(st);
            string where = game
                ? L10n.Format(MenuSource(st) == "plugged" ? "SavedFor0PluggedIn" : "SavedFor0OnBattery", _menuGame?.Name ?? L10n.Get("ThisGame"))
                : L10n.Get(MenuSource(st) == "plugged" ? "DefaultWhilePluggedIn" : "DefaultWhileOnBattery");
            if (_menuHud == null)
            {
                _menuHud = new Border
                {
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10, 18, 10), Background = Brush(0xEB, 0x11, 0x14, 0x12),
                    BorderBrush = Brush(0x1A, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 84, 0, 0),
                    OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) },
                };
            }
            _menuHud.Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 14,
                Children =
                {
                    new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Brush(0xFF, 0x84, 0xE0, 0x8C), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = MenuModeLabel(st), FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = where, FontSize = 13.5, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), VerticalAlignment = VerticalAlignment.Center },
                },
            };
            if (!GameMenuOverlay.Children.Contains(_menuHud)) GameMenuOverlay.Children.Add(_menuHud);
            _menuHud.Opacity = 1;
            _menuHudTimer ??= DispatcherQueue.CreateTimer();
            _menuHudTimer.Stop();
            _menuHudTimer.Interval = TimeSpan.FromMilliseconds(1600);
            _menuHudTimer.IsRepeating = false;
            _menuHudTimer.Tick += HideHud;
            _menuHudTimer.Start();
            void HideHud(DispatcherQueueTimer t, object? _) { t.Tick -= HideHud; if (_menuHud != null) _menuHud.Opacity = 0; }
        }

        private static Border SmallGlyph(string key) => new()
        {
            MinWidth = 28, Height = 20, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.5), Padding = new Thickness(5, 0, 5, 0),
            BorderBrush = Brush(0xE6, 0xFF, 0xFF, 0xFF), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = 10, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight },
        };

        // ── Building ────────────────────────────────────────────────────

        private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));

        /// <summary>LB / RB beside the tabs: an outlined rounded box, as on Home.</summary>
        private static Border TabGlyph(string key) => new()
        {
            MinWidth = 32, Height = 24, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 0, 6, 0),
            BorderBrush = Brush(0xE6, 0xFF, 0xFF, 0xFF), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight },
        };

        /// <summary>Hint glyphs in the footer: round for one letter, rounded box for longer labels, as on Home.</summary>
        private static Border HintGlyph(string key) => new()
        {
            MinWidth = 26, Height = 26, CornerRadius = new CornerRadius(key.Length == 1 ? 13 : 7), BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 0, 6, 0),
            BorderBrush = Brush(0xE6, 0xFF, 0xFF, 0xFF),
            Child = new TextBlock { Text = key, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight },
        };

        private static Border KeyGlyph(string key, Brush? fg = null) => new()
        {
            MinWidth = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Padding = new Thickness(5, 0, 5, 0),
            BorderBrush = fg ?? Brush(0xFF, 0xA3, 0xAB, 0xA6),
            Child = new TextBlock { Text = key, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = fg ?? Brush(0xFF, 0xA3, 0xAB, 0xA6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight },
        };

        private void BuildGameMenu(Border? previewHost = null)
        {
            if (previewHost == null) GameMenuOverlay.Children.Clear();
            _menuAsk = null; _menuAskEl = null;
            StopClip();
            _menuSheets.Clear();
            _menuHud = null;
            _menuTabMarks.Clear();
            _menuCloseHint = null;
            _menuPauseIcon = null;
            _menuPauseLabel = null;
            _menuSidebar = null;
            _menuBackdrop = null;

            var visuals = new Grid { Opacity = 0, OpacityTransition = new ScalarTransition { Duration = MenuFade } };
            _menuVisuals = visuals;
            if (_menuHome && previewHost == null) BuildHomeSidebar(visuals);
            else BuildFullScreenMenu(visuals, previewHost);

            if (previewHost == null) GameMenuOverlay.Children.Add(visuals);
            else
            {
                visuals.Width = 1140;
                visuals.Height = 640;
                previewHost.Child = new Viewbox { Child = visuals, StretchDirection = StretchDirection.DownOnly };
                visuals.Opacity = 1;
            }
            FillMenuBody();
        }

        /// <summary>Over a game (and the tour's preview of that): full screen, over a lightly blurred and darkened copy of the game.</summary>
        private void BuildFullScreenMenu(Grid visuals, Border? previewHost)
        {
            // The game behind the menu: the copy taken as the menu opened, blurred off the UI thread and faded in when it
            // is ready (the compositor shows the frozen game beneath meanwhile). Without a copy, the clip recorder's last
            // frame; without that either, the darkening alone.
            var backdrop = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, OpacityTransition = new ScalarTransition { Duration = MenuFade } };
            _menuBackdrop = backdrop;
            visuals.Children.Add(backdrop);
            if (previewHost != null) _ = ShowPreviewBackdropAsync(backdrop);
            else if (_menuCapture is { } capture) _ = ShowBackdropAsync(backdrop, capture, MenuBlurRadius);
            else if (_menuGame != null && ClipRecorder.LatestBlurred(PowerService.GameProcessIds(_menuGame), MenuRecordedBlurRadius) is { } recorded)
                _ = ShowBackdropAsync(backdrop, new MenuBackdrop(ClipRecorder.Width, ClipRecorder.Height, recorded), 0);
            visuals.Children.Add(new Border { Background = Brush(MenuGameDarken, 8, 9, 9) });
            visuals.Children.Add(new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0),
                    GradientStops = { new GradientStop { Color = Color.FromArgb(MenuTextShade, 8, 9, 9), Offset = 0 }, new GradientStop { Color = Color.FromArgb(MenuTextShade / 3, 8, 9, 9), Offset = 0.45 }, new GradientStop { Color = Color.FromArgb(0, 8, 9, 9), Offset = 0.75 } },
                },
            });
            visuals.Children.Add(new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0),
                    GradientStops = { new GradientStop { Color = Color.FromArgb(MenuFooterShade, 8, 9, 9), Offset = 0 }, new GradientStop { Color = Color.FromArgb(0, 8, 9, 9), Offset = 0.35 } },
                },
            });

            var layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(76) });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });

            // Top bar, like Home: a status chip, text tabs between LB / RB, then battery and time.
            var top = new Grid { Padding = new Thickness(40, 0, 40, 0) };
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            _menuPauseIcon = new FontIcon { FontSize = 12 };
            _menuPauseLabel = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold };
            RefreshMenuPauseStatus();
            top.Children.Add(new Border
            {
                Height = 30, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 12, 0), Background = Brush(0x73, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                    Children = { _menuPauseIcon, _menuPauseLabel },
                },
            });

            var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 22, VerticalAlignment = VerticalAlignment.Center };
            tabs.Children.Add(TabGlyph("LB"));
            foreach (var tab in _menuTabs)
            {
                var label = new TextBlock { Text = MenuTabName(tab), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center };
                var bar = new Border { Width = 26, Height = 3, CornerRadius = new CornerRadius(2), Background = Brush(0xFF, 0xFF, 0xFF, 0xFF), HorizontalAlignment = HorizontalAlignment.Center };
                var t = new Border { Background = Brush(0, 0, 0, 0), Child = new StackPanel { Spacing = 4, Children = { label, bar } }, Padding = new Thickness(0, 7, 0, 0) };
                if (previewHost == null) t.Tapped += (_, _) => SetMenuTab(tab);
                _menuTabMarks.Add(on =>
                {
                    label.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
                    label.Foreground = on ? Brush(0xFF, 0xFF, 0xFF, 0xFF) : Brush(0xFF, 0xB8, 0xBF, 0xBB);
                    bar.Opacity = on ? 1 : 0;
                });
                tabs.Children.Add(t);
            }
            tabs.Children.Add(TabGlyph("RB"));
            Grid.SetColumn(tabs, 1);
            top.Children.Add(tabs);

            _menuStatus = new TextBlock { FontSize = 15, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_menuStatus, 2);
            top.Children.Add(_menuStatus);
            layout.Children.Add(top);

            _menuBody = new Grid();
            Grid.SetRow(_menuBody, 1);
            layout.Children.Add(_menuBody);

            // Footer: button hints bottom right, like Home
            var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 40, 0) };
            var prompts = new List<(string, string)> { ("A", L10n.Get("Select")) };
            if (PowerService.Supported) prompts.Add(("LT / RT", L10n.Get("PowerMode")));
            prompts.Add(("Y", L10n.Get("CloseSuspendedGame")));
            prompts.Add(("B", L10n.Get("Resume")));
            foreach (var (k, l) in prompts)
            {
                var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { HintGlyph(k), new TextBlock { Text = l, FontSize = 14.5, VerticalAlignment = VerticalAlignment.Center } } };
                if (k == "Y") _menuCloseHint = hint;
                hints.Children.Add(hint);
            }
            Grid.SetRow(hints, 2);
            layout.Children.Add(hints);
            visuals.Children.Add(layout);
        }

        /// <summary>Blur a copy of the game off the UI thread, then fade it in behind the menu if the menu is still the same.</summary>
        private async Task ShowBackdropAsync(Image target, MenuBackdrop frame, int radius)
        {
            try
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                await Task.Run(() => frame.Blur(radius));
                if (!ReferenceEquals(target, _menuBackdrop)) return; // closed (or rebuilt) meanwhile
                var bitmap = new WriteableBitmap(frame.Width, frame.Height);
                using (var buffer = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer))
                    buffer.Write(frame.Pixels, 0, frame.Pixels.Length);
                bitmap.Invalidate();
                target.Source = bitmap;
                target.Opacity = 1;
                DebugLogger.Log($"[GameMenu] backdrop {frame.Width}x{frame.Height}, blur {radius}, ready in {started.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { DebugLogger.Log("[GameMenu] backdrop failed: " + ex.Message); }
        }

        /// <summary>The tour's preview: the sample game art at the size a copy of a 1080p game would be, given the same blur.</summary>
        private async Task ShowPreviewBackdropAsync(Image target)
        {
            try
            {
                var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(ShellPreview.SampleGameArt);
                using var stream = await file.OpenReadAsync();
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                uint w = 960, h = Math.Max(1, (uint)Math.Round(decoder.PixelHeight * 960.0 / Math.Max(1, decoder.PixelWidth)));
                var data = await decoder.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
                    new Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant },
                    Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
                if (!ReferenceEquals(target, _menuBackdrop)) return;
                await ShowBackdropAsync(target, new MenuBackdrop((int)w, (int)h, data.DetachPixelData()), MenuBlurRadius);
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[GameMenu] preview backdrop failed: " + ex.Message);
                if (ReferenceEquals(target, _menuBackdrop)) { target.Source = new BitmapImage(ShellPreview.SampleGameArt); target.Opacity = 1; }
            }
        }

        // ── Home: the sidebar ───────────────────────────────────────────

        /// <summary>About a third of the screen, within these (in the shell's units, after Interface size).</summary>
        private const double SidebarMinWidth = 400, SidebarMaxWidth = 520;
        /// <summary>The sidebar's inner margin; the list, the dialogs and the toast keep to it.</summary>
        private const double SidebarInset = 18;
        /// <summary>How dark Home gets beside the sidebar: light, so its art stays easy to see.</summary>
        private const byte SidebarHomeDim = 0x4D; // ≈ 30 %
        private static readonly TimeSpan SidebarSlide = TimeSpan.FromMilliseconds(220);
        private Border? _menuSidebar;
        private double _menuSidebarWidth = SidebarMinWidth;

        private static string MenuTabGlyph(MenuTab tab) => tab switch
        {
            MenuTab.Performance => "", // SpeedHigh
            MenuTab.Display => "",     // TVMonitor
            MenuTab.System => "",      // PowerButton
            _ => "",                   // Game (a controller): the Controller and Game tabs
        };

        /// <summary>
        /// The menu over Home: a sidebar on the left (as the app's side panels look and move), Home lightly dimmed to its
        /// right. A tap on Home closes it. Its tabs are icons, the current one with its name; the rows are the same as the
        /// full-screen menu's (BuildMenuSettings draws them narrower here).
        /// </summary>
        private void BuildHomeSidebar(Grid visuals)
        {
            double room = Root.ActualWidth > 0 ? Root.ActualWidth : 1280;
            _menuSidebarWidth = Math.Clamp(room / 3, SidebarMinWidth, SidebarMaxWidth);

            var dim = new Border { Background = Brush(SidebarHomeDim, 0, 0, 0) };
            dim.Tapped += (_, e) => { e.Handled = true; CloseHomeMenu(); };
            visuals.Children.Add(dim);

            var layout = new Grid { Padding = new Thickness(SidebarInset, 30, SidebarInset, 18) };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Clock and battery (ApplyMenuState fills them in), then the tabs.
            _menuStatus = new TextBlock { FontSize = 15, FontWeight = FontWeights.Medium, Margin = new Thickness(6, 0, 6, 16) };
            layout.Children.Add(_menuStatus);

            var strip = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            strip.ColumnDefinitions.Add(new ColumnDefinition());
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            strip.Children.Add(TabGlyph("LB"));
            // Icons only; a dot under the current one (MoveTabDot) shows where you are.
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 26, HorizontalAlignment = HorizontalAlignment.Center };
            _tabIcons.Clear();
            _tabDotIndex = -1;
            foreach (var tab in _menuTabs)
            {
                var icon = new FontIcon { Glyph = MenuTabGlyph(tab), FontSize = 20 };
                var t = new Border { Background = Brush(0, 0, 0, 0), Padding = new Thickness(8, 6, 8, 6), Child = icon };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(t, MenuTabName(tab));
                t.Tapped += (_, _) => SetMenuTab(tab);
                icon.OpacityTransition = new ScalarTransition { Duration = TabFade };
                _menuTabMarks.Add(on => icon.Opacity = on ? 1 : 0.55);
                _tabIcons.Add(t);
                row.Children.Add(t);
            }
            _tabDotCanvas = new Canvas { Height = TabDotSize, Margin = new Thickness(0, 4, 0, 0) };
            BuildTabDot(_tabDotCanvas);
            var icons = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
            icons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            icons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            icons.Children.Add(row);
            Grid.SetRow(_tabDotCanvas, 1);
            icons.Children.Add(_tabDotCanvas);
            // Placed once the icons have a size (and again if they are laid out anew), without the slide.
            icons.SizeChanged += (_, _) => MoveTabDot(MenuTabIndex(), animate: false);
            Grid.SetColumn(icons, 1);
            strip.Children.Add(icons);
            var rb = TabGlyph("RB");
            Grid.SetColumn(rb, 2);
            strip.Children.Add(rb);
            Grid.SetRow(strip, 1);
            layout.Children.Add(strip);

            _menuBody = new Grid();
            Grid.SetRow(_menuBody, 2);
            layout.Children.Add(_menuBody);

            var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(6, 12, 0, 0) };
            var prompts = new List<(string, string)> { ("A", L10n.Get("Select")) };
            if (PowerService.Supported) prompts.Add(("LT / RT", L10n.Get("PowerMode")));
            prompts.Add(("B", L10n.Get("Close")));
            foreach (var (k, l) in prompts)
                hints.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { PadPanel.Glyph(k), new TextBlock { Text = l, FontSize = 13, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center } } });
            Grid.SetRow(hints, 3);
            layout.Children.Add(hints);

            _menuSidebar = new Border
            {
                Width = _menuSidebarWidth, HorizontalAlignment = HorizontalAlignment.Left,
                Background = Brush(0xF5, 0x17, 0x1A, 0x19), BorderBrush = Brush(0x14, 0xFF, 0xFF, 0xFF), BorderThickness = new Thickness(0, 0, 1, 0),
                Child = layout,
                Translation = new System.Numerics.Vector3(-(float)_menuSidebarWidth, 0, 0),
                TranslationTransition = new Vector3Transition { Duration = SidebarSlide },
            };
            visuals.Children.Add(_menuSidebar);
        }

        // The sidebar's tab dot: a dot under the current icon. On a tab change its leading edge sets off first and the
        // trailing edge follows a moment later, so it draws out into a short line on the way and closes back into a dot.
        // Both edges are compositor animations (and the dot a composition shape, so its ends stay round): they run at
        // the display's rate whatever the UI thread is doing, such as building the next tab's rows.
        private const float TabDotSize = 6;
        private static readonly TimeSpan TabDotLead = TimeSpan.FromMilliseconds(260);   // the leading edge's move
        private static readonly TimeSpan TabDotTrailDelay = TimeSpan.FromMilliseconds(55);
        private static readonly TimeSpan TabDotTrail = TimeSpan.FromMilliseconds(300);  // the trailing edge's move
        private static readonly TimeSpan TabFade = TimeSpan.FromMilliseconds(180);      // icons dimming, rows fading in
        private const float TabRowsSlide = 14;                                          // how far the next tab's rows slide in
        private readonly List<FrameworkElement> _tabIcons = new();
        private Canvas? _tabDotCanvas;
        private Microsoft.UI.Composition.CompositionPropertySet? _tabDotEdges;
        private int _tabDotIndex = -1;
        private float _tabDotCenter;

        private int MenuTabIndex()
        {
            for (int i = 0; i < _menuTabs.Count; i++) if (_menuTabs[i] == _menuTab) return i;
            return -1;
        }

        /// <summary>The dot: a rounded rectangle whose left and right edges (L, R) are two animatable numbers.</summary>
        private void BuildTabDot(Canvas host)
        {
            var compositor = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(host).Compositor;
            var shape = compositor.CreateRoundedRectangleGeometry();
            shape.CornerRadius = new System.Numerics.Vector2(TabDotSize / 2);
            var sprite = compositor.CreateSpriteShape(shape);
            sprite.FillBrush = compositor.CreateColorBrush(Microsoft.UI.Colors.White);
            var visual = compositor.CreateShapeVisual();
            visual.RelativeSizeAdjustment = System.Numerics.Vector2.One;
            visual.Shapes.Add(sprite);
            _tabDotEdges = compositor.CreatePropertySet();
            _tabDotEdges.InsertScalar("L", -100);
            _tabDotEdges.InsertScalar("R", -100 + TabDotSize);
            var offset = compositor.CreateExpressionAnimation("Vector2(e.L, 0)");
            offset.SetReferenceParameter("e", _tabDotEdges);
            shape.StartAnimation("Offset", offset);
            var size = compositor.CreateExpressionAnimation("Vector2(Max(e.R - e.L, h), h)");
            size.SetReferenceParameter("e", _tabDotEdges);
            size.SetScalarParameter("h", TabDotSize);
            shape.StartAnimation("Size", size);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(host, visual);
            _tabDotIndex = -1;
        }

        /// <summary>Put the dot under the tab's icon: straight there, or drawn out into a line on the way.</summary>
        private void MoveTabDot(int index, bool animate)
        {
            if (_menuSidebar == null || _tabDotCanvas == null || _tabDotEdges is not { } edges) return;
            if (index < 0 || index >= _tabIcons.Count || _tabIcons[index].ActualWidth <= 0) return;
            var icon = _tabIcons[index];
            float center = (float)icon.TransformToVisual(_tabDotCanvas).TransformPoint(new Windows.Foundation.Point(icon.ActualWidth / 2, 0)).X;
            float left = center - TabDotSize / 2, right = center + TabDotSize / 2;
            bool slide = animate && _tabDotIndex >= 0 && _tabDotIndex != index;
            _tabDotIndex = index;
            // A move under way stops where it is (StopAnimation keeps the current value) and the next starts from there.
            edges.StopAnimation("L");
            edges.StopAnimation("R");
            if (!slide)
            {
                edges.InsertScalar("L", left);
                edges.InsertScalar("R", right);
                _tabDotCenter = center;
                return;
            }
            bool toRight = center > _tabDotCenter;
            _tabDotCenter = center;
            var compositor = edges.Compositor;
            var lead = compositor.CreateScalarKeyFrameAnimation();
            lead.InsertKeyFrame(1, toRight ? right : left, compositor.CreateCubicBezierEasingFunction(new(0.3f, 0f), new(0.1f, 1f)));
            lead.Duration = TabDotLead;
            var trail = compositor.CreateScalarKeyFrameAnimation();
            trail.InsertKeyFrame(1, toRight ? left : right, compositor.CreateCubicBezierEasingFunction(new(0.45f, 0f), new(0.15f, 1f)));
            trail.Duration = TabDotTrail;
            trail.DelayTime = TabDotTrailDelay;
            edges.StartAnimation(toRight ? "R" : "L", lead);
            edges.StartAnimation(toRight ? "L" : "R", trail);
        }

        /// <summary>The dark layer under a dialog or dropdown: the whole screen over a game; over Home, only the sidebar.</summary>
        private Grid MenuScrim() => _menuSidebar != null
            ? new Grid { Background = Brush(0x99, 0, 0, 0), Width = _menuSidebarWidth, HorizontalAlignment = HorizontalAlignment.Left }
            : new Grid { Background = Brush(0x99, 0, 0, 0) };

        /// <summary>Dialogs and dropdowns over the menu: centred over a game; over Home, inside the sidebar.</summary>
        private void PlaceOverMenu(FrameworkElement box, double width)
        {
            if (_menuSidebar != null)
            {
                box.Width = _menuSidebarWidth - 2 * SidebarInset;
                box.HorizontalAlignment = HorizontalAlignment.Left;
                box.Margin = new Thickness(SidebarInset, 0, 0, 0);
            }
            else
            {
                box.Width = width;
                box.HorizontalAlignment = HorizontalAlignment.Center;
            }
        }

        private int _menuBodyBuild;

        private void FillMenuBody() => FillMenuBody(switching: false);

        /// <summary>
        /// The current tab's rows. On a tab change in the sidebar the dot and icons start moving first; the rows are built
        /// once that frame has gone out, then fade and slide in from the side the dot went, so the switch doesn't stall.
        /// </summary>
        private void FillMenuBody(bool switching)
        {
            if (_menuBody == null) return;
            for (int i = 0; i < _menuTabMarks.Count; i++)
                _menuTabMarks[i](i < _menuTabs.Count && _menuTabs[i] == _menuTab);
            float from = _tabDotCenter;
            MoveTabDot(MenuTabIndex(), animate: true);
            int build = ++_menuBodyBuild;
            if (switching && _menuSidebar != null)
            {
                _menuItems.Clear(); // nothing to press until the next rows are there
                float dir = _tabDotCenter >= from ? 1 : -1;
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    if (build != _menuBodyBuild || !_menuOpen || _menuBody == null) return;
                    FillMenuRows();
                    if (_menuBody.Children.Count == 0) return;
                    var rows = _menuBody.Children[0];
                    rows.Opacity = 0;
                    rows.Translation = new System.Numerics.Vector3(dir * TabRowsSlide, 0, 0);
                    rows.OpacityTransition = new ScalarTransition { Duration = TabFade };
                    rows.TranslationTransition = new Vector3Transition { Duration = TabFade };
                    // Only once the rows have been drawn at their start (one frame out), or the change would skip the fade.
                    int frames = 0;
                    void Reveal(object? sender, object e)
                    {
                        if (++frames < 2) return;
                        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= Reveal;
                        rows.Opacity = 1;
                        rows.Translation = System.Numerics.Vector3.Zero;
                    }
                    Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += Reveal;
                });
                return;
            }
            FillMenuRows();
        }

        private void FillMenuRows()
        {
            if (_menuBody == null) return;
            _menuBody.Children.Clear();
            _menuItems.Clear();
            _menuList = null;
            // The performance overlay would sit on the menu's top bar; it stays only where its own settings are. Over
            // Home it is left alone: the menu isn't over a game there.
            if (!_menuHome) OverlayService.HideForMenu(_menuOpen && _menuTab != MenuTab.Performance);
            if (_menuTab == MenuTab.Game) BuildMenuGameTab();
            else BuildMenuSettings(_menuTab);
            _menuFocus = Math.Clamp(_menuFocus, 0, Math.Max(0, _menuItems.Count - 1));
            UpdateMenuFocus();
            ApplyMenuState();
        }

        private MenuItem AddItem(Border el, int row, int col, Action? activate = null, Action<int>? adjust = null, Action<JsonObject>? update = null)
        {
            el.BorderThickness = new Thickness(3);
            el.BorderBrush = Brush(0, 0, 0, 0);
            var item = new MenuItem { El = el, Row = row, Col = col };
            _menuItems.Add(item);
            if (_tourMenuShowing) return item;
            item.Activate = activate;
            item.Adjust = adjust;
            item.Update = update;
            el.Tapped += (_, _) =>
            {
                _menuFocus = _menuItems.IndexOf(item);
                UpdateMenuFocus();
                if (item.Activate != null) item.Activate(); else item.Adjust?.Invoke(+1);
            };
            return item;
        }

        // Game tab
        private void BuildMenuGameTab()
        {
            var g = _menuGame!;
            var others = _tourMenuShowing
                ? new List<SuspendedGame> { new() { Key = "tour:fablewood", Name = "Fablewood", At = DateTime.Now.AddMinutes(-14) } }
                : QuickResume.Games.Where(x => x.Key != g.Key).GroupBy(x => x.Key).Select(x => x.First()).OrderByDescending(x => x.At).ToList();
            bool shelf = others.Count > 0;

            // One column that stacks naturally (nothing gets squeezed or clipped): hero, then Switch to.
            // Hero near the top, Switch to along the bottom, open space between them.
            var page = new Grid { Padding = new Thickness(64, 36, 40, 28) };
            page.RowDefinitions.Add(new RowDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Hero, like Home's: source chip, title, status line, then the buttons.
            var hero = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Top };
            hero.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 3, 9, 4), Background = Brush(0x8C, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = L10n.SourceLabel(g), FontSize = 12.5, FontWeight = FontWeights.SemiBold },
            });
            hero.Children.Add(new TextBlock { Text = g.Name, FontSize = shelf ? 38 : 44, FontWeight = FontWeights.ExtraBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left });

            var started = GameSession.StartedAt(g);
            string Played() => started is DateTime s0 ? Duration(DateTime.Now - s0) : "";
            var statusLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            var statusText = new TextBlock { FontSize = 15.5, Foreground = Brush(0xFF, 0xD4, 0xD9, 0xD6), VerticalAlignment = VerticalAlignment.Center };
            statusLine.Children.Add(statusText);
            // Power mode chip: LT / RT change it from anywhere in this menu.
            var modeText = new TextBlock { FontSize = 15.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            // Power mode between LT / RT glyphs (they change it); a popup confirms each change.
            _menuModeChip = new Border
            {
                VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
                    Children = { new TextBlock { Text = "·", FontSize = 15.5, Foreground = Brush(0xFF, 0xD4, 0xD9, 0xD6), VerticalAlignment = VerticalAlignment.Center },
                        SmallGlyph("LT"), modeText, SmallGlyph("RT") } },
            };
            if (PowerService.Supported) statusLine.Children.Add(_menuModeChip);
            hero.Children.Add(statusLine);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 6, 0, 0) };
            var defs = new (string Glyph, string Label, Action Act, bool Main)[]
            {
                ("A", L10n.Get("Resume"), () => ResumeFromMenu(), true),
                ("\uE80F", L10n.Get("Home"), MenuGoHome, false),
                ("\uE769", L10n.Get("Suspend"), MenuSuspend, false),
                ("\uE711", L10n.Get("CloseGame"), MenuAskClose, false),
                ("\uE712", L10n.Get("More"), () => OpenPicker(L10n.Get("More"), new List<(string, bool, Action)> { (L10n.Get("Screenshot"), false, MenuScreenshot), (L10n.Get("HoldActionGameBar"), false, () => MenuSystemAction("gamebar")), (L10n.Get("HoldActionTaskView"), false, () => MenuSystemAction("taskview")), (L10n.Get("CommandCenterWidget"), false, MenuWidget) }), false),
            };
            foreach (var d in defs)
            {
                var fg = d.Main ? Brush(0xFF, 0x0B, 0x1A, 0x0C) : Brush(0xFF, 0xFF, 0xFF, 0xFF);
                FrameworkElement icon = d.Glyph.Length == 1 && char.IsLetter(d.Glyph[0])
                    ? new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5), BorderBrush = fg,
                        Child = new TextBlock { Text = d.Glyph, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight } }
                    : new FontIcon { Glyph = d.Glyph, FontSize = 15, Foreground = fg };
                var btn = new Border
                {
                    Height = 44, CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 0, 18, 0),
                    Background = d.Main ? Brush(0xFF, 0x84, 0xE0, 0x8C) : Brush(0xB8, 0x3C, 0x42, 0x3F),
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center,
                        Children = { icon, new TextBlock { Text = d.Label, FontSize = 15.5, FontWeight = FontWeights.Bold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center } } },
                };
                buttons.Children.Add(btn);
                AddItem(btn, 0, buttons.Children.Count - 1, d.Act);
            }
            hero.Children.Add(buttons);
            page.Children.Add(hero);

            // Bottom: "Switch to" — suspended games (their last frame) and Home
            if (shelf)
            {
                var head = new Grid();
                head.Children.Add(new TextBlock { Text = L10n.Get("SwitchToHeading"), FontSize = 13, FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6) });
                long held = _tourMenuShowing ? 3L << 30 : QuickResume.Games.Sum(x => x.CommitBytes);
                head.Children.Add(new TextBlock
                {
                    Text = L10n.Format("Text000GBHeldBySuspendedGames", held / 1073741824.0),
                    FontSize = 13, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), HorizontalAlignment = HorizontalAlignment.Right,
                });
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20, Padding = new Thickness(14, 12, 14, 12) };
                int col = 0;
                foreach (var other in others)
                {
                    var game = LibraryService.Games.FirstOrDefault(x => x.Key == other.Key);
                    var key = other.Key;
                    // The clip (first frame frozen, plays when highlighted); without one, the game's art.
                    string? art = game?.LocalLandscape ?? game?.LocalHero ?? game?.LocalCover;
                    var card = SwitchCard(art, other.Name, L10n.Format("Suspended0Ago", Duration(DateTime.Now - other.At)), null);
                    if (art == null && game != null) _ = FillCardArtAsync(card, game);
                    if (SettingsStore.Data.ClipsInMenu && other.Clip != null)
                    {
                        if (ClipSheet.Ready(other.Clip) is { } sheet) UseSheet(card, sheet);
                        else
                        {
                            var pending = card;
                            _ = ClipSheet.LoadAsync(other.Clip).ContinueWith(t => DispatcherQueue.TryEnqueue(() =>
                            {
                                if (t.Result is { } loaded && _menuOpen && pending.Parent != null) { UseSheet(pending, loaded); UpdateClip(); }
                            }), TaskScheduler.Default);
                        }
                    }
                    row.Children.Add(card);
                    var item = AddItem(card, 1, col++, () => MenuSwitchTo(key));
                    item.Suspended = other;
                    item.Close = () => AskKillSuspended(other);
                }
                var home = SwitchCard(null, L10n.Get("Home"), L10n.Format("Suspends0", g.Name), "");
                row.Children.Add(home);
                AddItem(home, 1, col, () =>
                {
                    var error = SuspendMenuGame(g);
                    if (error != null) { ShowToast(L10n.Format("CantSuspend0", error), ms: 4500); return; }
                    ReturnHomeFromGameMenu();
                });
                var shelfPanel = new StackPanel { Spacing = 10, Children = { head, new ScrollViewer { Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled } } };
                Grid.SetRow(shelfPanel, 1);
                page.Children.Add(shelfPanel);
            }

            // Live numbers (not focusable): piggyback on the resume button's update.
            if (_tourMenuShowing)
            {
                statusText.Text = L10n.Get("Paused");
                modeText.Text = L10n.Get("Performance17W");
            }
            else _menuItems[0].Update = st =>
            {
                var parts = new List<string> { MenuGamePaused ? L10n.Get("Paused") : L10n.Get("Running") };
                if (Played() is { Length: > 0 } p) parts.Add(L10n.Format("PlayingFor0", p));
                if (FpsService.Current() is { } f) parts.Add(f.Fps + " FPS");
                statusText.Text = string.Join("  ·  ", parts);
                modeText.Text = MenuModeLabel(st);
            };
            _menuBody!.Children.Add(page);
        }

        /// <summary>Games with no artwork of their own on disk (added by hand, Xbox…) get Scarlett's copy, unless a clip is showing.</summary>
        private async Task FillCardArtAsync(Border card, Game game)
        {
            try
            {
                var path = await ArtworkService.GetAsync(game, ArtKind.Landscape) ?? await ArtworkService.GetAsync(game, ArtKind.Hero);
                if (path == null || _menuSheets.ContainsKey(card)) return;
                if (ClipSheet.ArtBrush(path) is { } brush) card.Background = brush;
            }
            catch (Exception ex) { DebugLogger.Log("[GameMenu] card artwork failed: " + ex.Message); }
        }

        /// <summary>A "Switch to" card: the game's last frame (or art), its name and when it was suspended.</summary>
        private Border SwitchCard(string? image, string name, string sub, string? glyph)
        {
            // The picture is the card's background brush, so it follows the rounded corners.
            Brush back = Brush(0xFF, 0x1B, 0x22, 0x1D);
            if (image != null)
            {
                back = ClipSheet.ArtBrush(image) ?? back;
            }
            var inner = new Grid();
            if (glyph != null) inner.Children.Add(new FontIcon { Glyph = glyph, FontSize = 30, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 26) });
            inner.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0),
                    GradientStops = { new GradientStop { Color = Color.FromArgb(0xD9, 0, 0, 0), Offset = 0 }, new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0.7 } },
                },
            });
            inner.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 10), Spacing = 1,
                Children =
                {
                    new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = sub, FontSize = 12, Foreground = Brush(0xC0, 0xFF, 0xFF, 0xFF), TextTrimming = TextTrimming.CharacterEllipsis },
                },
            });
            var card = new Border { Width = 236, Height = 133, CornerRadius = new CornerRadius(12), Background = back, Child = inner, Tag = "grow" };
            card.CenterPoint = new System.Numerics.Vector3(118, 66.5f, 0);
            card.ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(160) };
            return card;
        }

        private static string Duration(TimeSpan t) => t.TotalHours >= 1
            ? L10n.Format("DurationHoursMinutes", (int)t.TotalHours, t.Minutes)
            : L10n.Format("DurationMinutes", Math.Max(1, t.Minutes));

        private static Border Card(string title, UIElement content) => new()
        {
            Background = Brush(0x17, 0xFF, 0xFF, 0xFF), CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16, 20, 18),
            Child = new StackPanel
            {
                Spacing = 12,
                Children = { new TextBlock { Text = title.ToUpperInvariant(), FontSize = 12, FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92) }, content },
            },
        };

        /// <summary>
        /// The settings list is as wide as the screen allows, up to 1040: a large Interface size leaves less room than that.
        /// In the sidebar, its width inside the margins (and its 1 px edge).
        /// </summary>
        private double MenuListWidth => _menuSidebar != null ? _menuSidebarWidth - 2 * SidebarInset - 1
            : GameMenuOverlay.ActualWidth > 0 ? Math.Clamp(GameMenuOverlay.ActualWidth - 80, 320, 1040) : 1040;

        private void FitMenuList()
        {
            if (_menuList != null) _menuList.Width = MenuListWidth;
        }

        // Settings tabs: one centred list (like Xbox settings) with section headings. Up / Down move,
        // Left / Right change the value, A changes it too or runs the action. In the Home sidebar the same rows are drawn
        // denser: smaller type and padding, labels that wrap, and sliders on a line of their own under the label.
        private void BuildMenuSettings(MenuTab tab)
        {
            bool narrow = _menuSidebar != null;
            double listWidth = MenuListWidth;
            var cols = new StackPanel
            {
                Spacing = narrow ? 5 : 6, Width = listWidth,
                HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                Padding = narrow ? new Thickness(0, 6, 0, 24) : new Thickness(0, 20, 0, 40),
            };
            _menuList = cols;
            int row = 0;
            double labelSize = narrow ? 15 : 16, detailSize = narrow ? 12.5 : 13;
            var rowPadding = narrow ? new Thickness(14, 10, 14, 10) : new Thickness(20, 14, 20, 14);
            const double knobSize = 16;
            // The slider's track: fixed over a game; in the sidebar, the row's width less its padding, the focus border
            // (3 px each side) and the − / + either side of the track.
            double trackWidth = narrow ? Math.Max(120, listWidth - rowPadding.Left - rowPadding.Right - 6 - 2 * (12 + 10)) : 260;
            void AddCard(string title, Action<StackPanel> fill)
            {
                var body = new StackPanel { Spacing = narrow ? 5 : 6 };
                fill(body);
                if (body.Children.Count == 0) return;
                cols.Children.Add(new TextBlock { Text = title.ToUpperInvariant(), FontSize = narrow ? 12 : 13, FontWeight = FontWeights.Bold, CharacterSpacing = 80,
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), Margin = new Thickness(6, cols.Children.Count == 0 ? 0 : narrow ? 16 : 22, 0, 4) });
                cols.Children.Add(body);
            }
            // A row: label (+ detail) on the left; on the right the value with ‹ › (Left / Right change it),
            // a slider bar (fraction), or a ▾ for a dropdown / A for an action.
            Border Row(StackPanel host, string label, Func<JsonObject, string> value, Action? activate, Action<int>? adjust,
                       string? detail = null, Func<JsonObject, bool>? enabled = null, Func<JsonObject, double?>? fraction = null, bool dropdown = false)
            {
                var g = new Grid { ColumnSpacing = narrow ? 10 : 16 };
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = label, FontSize = labelSize, FontWeight = FontWeights.SemiBold, TextWrapping = narrow ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap });
                // The sidebar is labels and values only: no descriptions under them.
                if (detail != null && !narrow) text.Children.Add(new TextBlock { Text = detail, FontSize = detailSize, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), TextWrapping = TextWrapping.WrapWholeWords });
                g.Children.Add(text);
                var val = new TextBlock { FontSize = labelSize, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                // A long value wraps in the sidebar rather than pushing the label out.
                if (narrow) { val.MaxWidth = 150; val.TextWrapping = TextWrapping.WrapWholeWords; }
                var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = narrow ? 8 : 12, VerticalAlignment = VerticalAlignment.Center };
                Border? fill = null, knob = null;
                FrameworkElement? slider = null;
                if (fraction != null)
                {
                    var track = new Grid { Width = trackWidth, Height = knobSize, VerticalAlignment = VerticalAlignment.Center };
                    track.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Brush(0x33, 0xFF, 0xFF, 0xFF) });
                    fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Brush(0xFF, 0xFF, 0xFF, 0xFF), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                    track.Children.Add(fill);
                    knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = Brush(0xFF, 0xFF, 0xFF, 0xFF), HorizontalAlignment = HorizontalAlignment.Left };
                    track.Children.Add(knob);
                    slider = track;
                    var minus = new TextBlock { Text = "−", FontSize = 18, Width = narrow ? 12 : double.NaN, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), VerticalAlignment = VerticalAlignment.Center };
                    var plus = new TextBlock { Text = "+", FontSize = 18, Width = narrow ? 12 : double.NaN, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), VerticalAlignment = VerticalAlignment.Center };
                    if (narrow)
                    {
                        // The value beside the label, the slider on a second line across the row.
                        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 8, 0, 0), Children = { minus, track, plus } };
                        Grid.SetRow(bar, 1);
                        Grid.SetColumnSpan(bar, 2);
                        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                        g.Children.Add(bar);
                        val.MinWidth = 48;
                    }
                    else
                    {
                        right.Children.Add(minus);
                        right.Children.Add(track);
                        right.Children.Add(plus);
                        val.MinWidth = 64;
                    }
                    right.Children.Add(val);
                }
                else if (dropdown)
                {
                    right.Children.Add(val);
                    right.Children.Add(new FontIcon { Glyph = "\uE70D", FontSize = 14, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92) });
                }
                else if (adjust != null)
                {
                    right.Children.Add(new TextBlock { Text = "‹", FontSize = 20, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), VerticalAlignment = VerticalAlignment.Center });
                    val.MinWidth = narrow ? 96 : 150;
                    val.TextAlignment = TextAlignment.Center;
                    right.Children.Add(val);
                    right.Children.Add(new TextBlock { Text = "›", FontSize = 20, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), VerticalAlignment = VerticalAlignment.Center });
                }
                else
                {
                    right.Children.Add(val);
                    if (activate != null) right.Children.Add(KeyGlyph("A"));
                }
                Grid.SetColumn(right, 1);
                g.Children.Add(right);
                var el = new Border { CornerRadius = new CornerRadius(10), Padding = rowPadding, Background = Brush(0x14, 0xFF, 0xFF, 0xFF), Child = g };
                host.Children.Add(el);
                // Show the change straight away (not when Command Center next reports), and knock against the end when
                // the value can't go further.
                Action<int>? step = adjust == null ? null : dir =>
                {
                    var st0 = St();
                    string? before = st0 != null ? value(st0) : null;
                    double? fBefore = st0 != null ? fraction?.Invoke(st0) : null;
                    adjust(dir);
                    ApplyMenuState();
                    var st1 = St();
                    if (st1 == null) return;
                    double? fAfter = fraction?.Invoke(st1);
                    bool stuck = fraction != null
                        ? fAfter is double fa && fBefore is double fb && Math.Abs(fa - fb) < 0.0001 && (dir < 0 ? fa <= 0.001 : fa >= 0.999)
                        : before == value(st1);
                    if (stuck) SliderMotion.Bump(slider ?? (UIElement)val, dir);
                };
                AddItem(el, row++, 0, activate, step, st =>
                {
                    val.Text = value(st);
                    bool on = enabled?.Invoke(st) ?? true;
                    el.Opacity = on ? 1 : 0.45;
                    if (fill != null)
                        SliderMotion.To(fill, trackWidth * Math.Clamp(fraction!(st) ?? 0, 0, 1), w =>
                        {
                            fill.Width = w;
                            knob!.Margin = new Thickness(Math.Clamp(w - knobSize / 2, 0, trackWidth - knobSize), 0, 0, 0);
                        });
                });
                return el;
            }
            static T Step<T>(IList<T> list, T cur, int dir)
            {
                int i = list.IndexOf(cur);
                if (i < 0) return list[0];
                return list[Math.Clamp(i + dir, 0, list.Count - 1)]; // stops at the ends instead of wrapping
            }
            JsonObject? St() => _menuState;

            if (tab == MenuTab.Performance)
            {
                if (PowerService.Supported)
                    AddCard(_menuHome ? L10n.Get("PowerCard") : L10n.Get(PowerService.Source == PowerSource.Plugged ? "PowerPluggedIn" : "PowerOnBattery"), body =>
                {
                    var st0 = St();
                    bool hasGame = !_menuHome && (st0 == null || Obj(st0, "game") != null);
                    bool scarlett = st0 == null || Bool(st0, "scarlett") == true;
                    if (!scarlett)
                    {
                        body.Children.Add(new TextBlock { Text = PowerService.Oem(L10n.Get("ArmouryCrateControlSwitchScarlettPerformance")), FontSize = 14, Foreground = Brush(0xFF, 0xA3, 0xAB, 0xA6), TextWrapping = TextWrapping.WrapWholeWords, Margin = new Thickness(6, 0, 0, 0) });
                        return;
                    }
                    if (_menuHome)
                    {
                        // Over Home, both defaults (as Settings → Performance has them): what Scarlett sets outside games
                        // and for games without their own limit. The one for the power source in use now says so.
                        foreach (var source in new[] { PowerSource.Battery, PowerSource.Plugged })
                            Row(body, L10n.Get(source == PowerSource.Battery ? "OnBattery" : "PluggedIn"),
                                _ => PowerService.Describe(PowerService.DefaultWatts(source)) + (PowerService.Source == source ? L10n.Get("NowSuffix") : ""), null,
                                dir => { PowerService.SetDefaultWatts(source, PowerService.Step(PowerService.DefaultWatts(source), dir)); UpdateHeroMeta(); RefreshMenuState(); },
                                L10n.Get("OutsideGamesAndForGamesWithoutLimit"));
                        Row(body, L10n.Get("PowerDrawNow"), _ => PowerService.SystemDrawWatts is double draw ? $"{draw:0.0} W" : "—", null, null,
                            L10n.Get("PowerDrawNowDescription"));
                    }
                    else
                    {
                        if (hasGame)
                            Row(body, L10n.Get("GameProfile"), st => MenuProfileOn(st) ? L10n.Get("On") : L10n.Get("Off"), null, _ =>
                            {
                                var st = St(); if (st == null) return;
                                bool on = !MenuProfileOn(st);
                                var d = Obj(Obj(st, "watts"), "default");
                                var dm = Obj(Obj(Obj(st, "watts"), "manual"), "default");
                                foreach (var src in new[] { "battery", "plugged" })
                                    CommandCenterBridge.Run(new JsonObject { ["t"] = "watts", ["scope"] = "game", ["src"] = src, ["w"] = on ? (int)(Num(d, src) ?? 0) : -1, ["manual"] = on && Bool(dm, src) == true });
                                RefreshMenuState();
                            }, L10n.Format("On0KeepsItsOwnSettingsOffUsesYourDefaults", _menuGame?.Name ?? ""));
                        Row(body, L10n.Get("OperatingMode"), st =>
                        {
                            int w = MenuWatts(st);
                            return L10n.Get(MenuModes.First(x => x.Id == MenuMode(st)).Key) + (w > 0 ? $" · {w} W" : "");
                        }, null, dir =>
                        {
                            var st = St(); if (st == null) return;
                            var next = Step(MenuModes.Select(x => x.Id).ToList(), MenuMode(st), dir);
                            int w = MenuWatts(st);
                            if (next == "manual") MenuSetWatts(w > 0 ? w : 15, true);
                            else MenuSetWatts(MenuModes.First(x => x.Id == next).Watts, false);
                        }, L10n.Get("WindowsSilent13WPerformance17WTurbo25WManual"));
                        Row(body, L10n.Get("ManualPowerLimit"), st => MenuMode(st) == "manual" ? MenuWatts(st) + " W" : "—", null,
                            dir => { var st = St(); if (st == null) return; int w = MenuWatts(st); MenuSetWatts(Math.Clamp((w > 0 ? w : 15) + dir, 7, 35), true); },
                            L10n.Get("7To35WChangingItSwitchesToManual"), st => MenuMode(st) == "manual",
                            fraction: st => MenuMode(st) == "manual" ? (MenuWatts(st) - 7) / 28.0 : 0);
                    }
                    // Armoury Crate's other performance controls, Scarlett's while it controls performance. Each is one
                    // choice for the device, not per game (CpuBoost, FanProfiles).
                    if (st0 == null || Bool(Obj(st0, "sys"), "boost") != null)
                        Row(body, L10n.Get("CpuBoost"), st => Bool(Obj(st, "sys"), "boost") is bool b ? L10n.Get(b ? "On" : "Off") : "—", null, _ =>
                        {
                            if (Bool(Obj(St(), "sys"), "boost") is not bool b) return;
                            if (CommandCenterBridge.Run(new JsonObject { ["t"] = "boost", ["on"] = !b }) != null) ShowToast(L10n.Get("CpuBoostNotChanged"));
                            else Local(s2 => Sub(s2, "sys")["boost"] = !b);
                        }, L10n.Get("CpuBoostDescription"), st => Bool(Obj(st, "sys"), "boost") != null);
                    if (AllyPower.FanProfilesAvailable)
                        Row(body, L10n.Get("FanMode"), st => L10n.Get(FanProfiles.KeyFor(Str(Obj(st, "sys"), "fanMode"))), null, dir =>
                        {
                            var st = St(); if (st == null) return;
                            var next = Step(FanProfiles.Choices.Select(x => x.Id).ToList(), FanProfiles.Normalize(Str(Obj(st, "sys"), "fanMode")), dir);
                            Local(s2 => Sub(s2, "sys")["fanMode"] = next);
                            CommandCenterBridge.Run(new JsonObject { ["t"] = "fanMode", ["v"] = next });
                        }, L10n.Get("FanModeDescription"));
                    // The driver's frame rate limit: hidden where the graphics driver doesn't have it.
                    JsonObject? Frtc(JsonObject? st) => Obj(Obj(st, "gfx"), "frtc");
                    int FrtcValue(JsonObject? st) => Bool(Frtc(st), "on") == true ? (int)(Num(Frtc(st), "fps") ?? 0) : 0;
                    if (st0 == null || Bool(Frtc(st0), "sup") == true)
                        Row(body, L10n.Get("FrameRateLimit"), st => FrtcValue(st) is int fps and > 0 ? $"{fps} FPS" : L10n.Get("Off"), null, dir =>
                        {
                            var st = St(); if (st == null || Bool(Frtc(st), "sup") != true) return;
                            int cur = FrtcValue(st);
                            var steps = FrameRateLimits.Steps((int)(Num(Frtc(st), "min") ?? 0), (int)(Num(Frtc(st), "max") ?? 0), (int)(Num(Obj(st, "disp"), "hz") ?? 0), cur);
                            int next = Step(steps, cur, dir);
                            if (next == cur) return;
                            var cmd = new JsonObject { ["t"] = "gfx", ["what"] = "frtc", ["on"] = next > 0 };
                            if (next > 0) cmd["fps"] = next;
                            if (CommandCenterBridge.Run(cmd) != null) { ShowToast(L10n.Get("NotAvailableWithThisGraphicsDriver")); return; }
                            Local(s2 => { var f = Sub(Sub(s2, "gfx"), "frtc"); f["on"] = next > 0; if (next > 0) f["fps"] = next; });
                        }, L10n.Get("FrameRateLimitDescription"), st => Bool(Frtc(st), "sup") == true);
                });
                // The player's own Lossless Scaling, where it's installed (ShellPage.LosslessScaling.cs).
                if (LosslessScaling.Installed && _menuGame is { } lsGame)
                    AddCard("Lossless Scaling", body => FillLosslessScalingCard(body, lsGame,
                        (label, value, activate, adjust, detail) => Row(body, label, _ => value(), activate, adjust, detail)));
                AddCard(L10n.Get("PerformanceOverlay"), body =>
                {
                    string Ov(JsonObject st, string k) => Str(Obj(st, "ov"), k) ?? "";
                    void SetOv(string k, string v) { Local(st => Sub(st, "ov")[k] = v); CommandCenterBridge.Run(new JsonObject { ["t"] = "overlay", [k] = v }); }
                    Row(body, L10n.Get("Style"), st => L10n.Get(MenuOverlayStyles.FirstOrDefault(x => x.Id == Ov(st, "style")).Key ?? "Off"), null,
                        dir => { var st = St(); if (st == null) return; SetOv("style", Step(MenuOverlayStyles.Select(x => x.Id).ToList(), Ov(st, "style") is { Length: > 0 } v ? v : "off", dir)); },
                        string.Join(" · ", MenuOverlayStyles.Select(x => L10n.Get(x.Key))));
                    Row(body, L10n.Get("Position"), st => L10n.Get(MenuOverlayPos.FirstOrDefault(x => x.Id == Ov(st, "pos")).Key ?? "TopRight"), null, null,
                        enabled: st => Ov(st, "style") is not ("" or "off"), dropdown: true);
                    _menuItems[^1].Activate = () =>
                    {
                        var st = St(); if (st == null) return;
                        OpenPicker(L10n.Get("OverlayPosition"), MenuOverlayPos.Select(x => (L10n.Get(x.Key), Ov(st, "pos") == x.Id, (Action)(() => SetOv("pos", x.Id)))).ToList());
                    };
                    Row(body, L10n.Get("Size"), st => L10n.Get(Ov(st, "size") switch { "S" => "Small", "L" => "Large", _ => "Medium" }), null,
                        dir => { var st = St(); if (st == null) return; SetOv("size", Step(new List<string> { "S", "M", "L" }, Ov(st, "size") is { Length: > 0 } sz ? sz : "M", dir)); },
                        enabled: st => Ov(st, "style") is not ("" or "off"));
                    // The frame counter's one-time setup, here too (not only in the widget, which may not open). An earlier
                    // setup still waiting for a sign-out is finished by the same action, at once.
                    string fpsStatus = FpsService.Status;
                    if (fpsStatus == "setup")
                        Row(body, L10n.Get("SetUpFrameCounter"), _ => "", RunFpsSetup, null, L10n.Get("SetUpFrameCounterOnceDescription"));
                    else if (fpsStatus == "signin")
                        Row(body, L10n.Get("SetUpFrameCounter"), _ => "", RunFpsSetup, null, L10n.Get("FinishFrameCounterSetupDescription"));
                });
            }
            else if (tab == MenuTab.Display)
            {
                AddCard(L10n.Get("Screen"), body =>
                {
                    List<string> Modes(JsonObject st) => (Obj(st, "disp")?["modes"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList() ?? new();
                    List<int> Rates(JsonObject st) => (Obj(st, "disp")?["rates"] as JsonArray)?.Select(x => x?.GetValue<int>() ?? 0).Where(x => x > 0).ToList() ?? new();
                    string Cur(JsonObject st) => $"{Num(Obj(st, "disp"), "w"):0}x{Num(Obj(st, "disp"), "h"):0}";
                    Row(body, L10n.Get("Resolution"), st => Num(Obj(st, "disp"), "w") is double w ? $"{w:0} × {Num(Obj(st, "disp"), "h"):0}" : "—", () =>
                    {
                        var st = St(); if (st == null) return;
                        var modes = Modes(st);
                        OpenPicker(L10n.Get("Resolution"), modes.Select((m, i) => (m.Replace("x", " × ") + (i == 0 && !DeviceProfile.IsLivingRoom ? L10n.Get("NativeSuffix") : ""), m == Cur(st), (Action)(() =>
                        {
                            var p = m.Split('x');
                            ChangeMenuDisplay(int.Parse(p[0]), int.Parse(p[1]), (int)(Num(Obj(st, "disp"), "hz") ?? 0));
                        }))).ToList());
                    }, null, L10n.Get("LowerResolutionsRunFasterAndUseLessPower"), dropdown: true);
                    Row(body, L10n.Get("RefreshRate"), st => Num(Obj(st, "disp"), "hz") is double hz ? $"{hz:0} Hz" : "—", () =>
                    {
                        var st = St(); if (st == null) return;
                        int cur = (int)(Num(Obj(st, "disp"), "hz") ?? 0);
                        OpenPicker(L10n.Get("RefreshRate"), Rates(st).Select(r => ($"{r} Hz", r == cur, (Action)(() =>
                        {
                            ChangeMenuDisplay(0, 0, r);
                        }))).ToList());
                    }, null, dropdown: true);
                    if (!DeviceProfile.IsLivingRoom)
                        Row(body, L10n.Get("Brightness"), st => Num(Obj(st, "disp"), "bright") is double b ? $"{b:0}%" : "—", null, dir =>
                    {
                        var st = St(); if (st == null) return;
                        int b = Math.Clamp((int)(Num(Obj(st, "disp"), "bright") ?? 50) + dir * 5, 0, 100);
                        Local(s2 => Sub(s2, "disp")["bright"] = b);
                        CommandCenterBridge.Run(new JsonObject { ["t"] = "brightness", ["v"] = b });
                    }, enabled: st => Num(Obj(st, "disp"), "bright") != null, fraction: st => Num(Obj(st, "disp"), "bright") / 100);
                });
                // A living-room PC may have any graphics card.
                if (!DeviceProfile.IsLivingRoom)
                    AddCard(L10n.Get("AMDRadeon"), body =>
                    {
                        // The driver's FSR and frame generation, as Settings → Graphics and the Command Center widget set
                        // them (AmdGraphics). What the driver doesn't offer is left out; with neither, so is the card.
                        var amd = AmdGraphics.Read();
                        string OnOff(bool on) => L10n.Get(on ? "On" : "Off");
                        void Report(string? error) { if (error != null) ShowToast(error); ApplyMenuState(); }
                        if (amd.Fsr.Supported)
                        {
                            Row(body, L10n.Get("FSRRadeonSuperResolution"), _ => OnOff(AmdGraphics.Read().Fsr.On), null,
                                _ => Report(AmdGraphics.SetFsr(!AmdGraphics.Read().Fsr.On, null)), L10n.Get("FSRRadeonSuperResolutionDescription"));
                            static double? Share(AmdGraphics.Feature f) => f.On && f.Max > f.Min ? (double)(f.Sharpness - f.Min) / (f.Max - f.Min) : null;
                            Row(body, L10n.Get("FSRSharpness"), _ => Share(AmdGraphics.Read().Fsr) is double v ? $"{Math.Round(100 * v):0}%" : "—", null, dir =>
                            {
                                var f = AmdGraphics.Read().Fsr;
                                if (f.On) Report(AmdGraphics.SetFsr(null, Math.Clamp(f.Sharpness + dir * Math.Max(1, (f.Max - f.Min) / 10), f.Min, f.Max)));
                            }, enabled: _ => AmdGraphics.Read().Fsr.On, fraction: _ => Share(AmdGraphics.Read().Fsr) ?? 0);
                        }
                        if (amd.FrameGen.Supported)
                            Row(body, L10n.Get("FrameGenerationAFMF"), _ => OnOff(AmdGraphics.Read().FrameGen.On), null,
                                _ => Report(AmdGraphics.SetFrameGen(!AmdGraphics.Read().FrameGen.On)), L10n.Get("FrameGenerationAFMFDescription"));
                    });
            }
            else if (tab == MenuTab.Controller)
            {
                AddCard(L10n.Get("ControllerMapping"), body =>
                {
                    if (_menuGame is { } game)
                        Row(body, L10n.Get("ThisGame"), _ => L10n.Get(ControllerMap.HasOwnMap(game) ? "Custom" : "Default"),
                            () => OpenControllerMap(game), null);
                    Row(body, L10n.Get("DefaultGameMap"), _ => "", () => OpenControllerMap(null), null,
                        L10n.Get("AssignKeyboardKeysToControllerButtons"));
                });
                if (TriggersAdjustable)
                    AddCard(_menuGame is { } tg ? L10n.Format("Triggers0", tg.Name) : L10n.Get("Triggers"), body =>
                    {
                        var tgame = _menuGame;
                        body.Children.Add(new TriggerMeter(null, () => TriggerPoints(tgame), height: narrow ? 110 : 130, hint: false) { Margin = new Thickness(0, 4, 0, 4) });
                        // With the game in front, Windows only shares one combined trigger reading with Scarlett. Over Home
                        // Scarlett is in front and reads both.
                        if (!_menuHome)
                            body.Children.Add(new TextBlock
                            {
                                Text = L10n.Get("OverGameScarlettSeesOneTrigger"),
                                FontSize = 13, TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Center,
                                TextAlignment = TextAlignment.Center, Foreground = Brush(0xFF, 0x8F, 0x98, 0x92), Margin = new Thickness(0, 0, 0, 8),
                            });
                        foreach (var left in new[] { true, false })
                            Row(body, L10n.Get(left ? "LeftTriggerActuation" : "RightTriggerActuation"), _ => TriggerValue(tgame, left), null,
                                dir => AdjustTrigger(tgame, left, dir),
                                left ? L10n.Get("HowFarYouPullBeforeItCountsAsFully") : null,
                                fraction: _ => (left ? TriggerPoints(tgame).Left : TriggerPoints(tgame).Right) / 100.0);
                        if (tgame != null)
                            Row(body, L10n.Get("UseTheDefaultTriggers"), _ => GameControllerMapping.TriggersOf(tgame, inherit: false) == null ? L10n.Get("InUse") : "",
                                () => { SettingsStore.Data.GameTriggers.Remove(tgame.Key); SettingsStore.Save(); }, null);
                    });
            }
            else
            {
                if (DeviceProfile.IsLivingRoom)
                    AddCard(L10n.Get("QuickSettings"), body => Row(body, L10n.Get("AudioDisplayAndConnections"),
                        _ => "", () => OpenFromMenu(OpenLivingRoomQuickSettings), null));
                AddCard(L10n.Get("Sound"), body =>
                {
                    Row(body, L10n.Get("Volume"), st => Num(Obj(st, "sys"), "vol") is double v ? $"{v:0}" : "—", null, dir =>
                    {
                        var st = St(); if (st == null) return;
                        int v = Math.Clamp((int)(Num(Obj(st, "sys"), "vol") ?? 50) + dir * 5, 0, 100);
                        Local(s2 => Sub(s2, "sys")["vol"] = v);
                        CommandCenterBridge.Run(new JsonObject { ["t"] = "volume", ["v"] = v });
                    }, fraction: st => Num(Obj(st, "sys"), "vol") / 100);
                    Row(body, L10n.Get("Mute"), st => Bool(Obj(st, "sys"), "mute") == true ? L10n.Get("On") : L10n.Get("Off"), null, _ =>
                    {
                        bool on = !(Bool(Obj(St(), "sys"), "mute") ?? false);
                        Local(s2 => Sub(s2, "sys")["mute"] = on);
                        CommandCenterBridge.Run(new JsonObject { ["t"] = "mute", ["on"] = on });
                    });
                });
                if (PowerService.Supported)
                    AddCard(L10n.Get("Battery"), body =>
                {
                    Row(body, L10n.Get("ChargeLimit"), st => $"{Num(Obj(st, "sys"), "charge") ?? 100:0}%", null, dir =>
                    {
                        var st = St(); if (st == null) return;
                        int next = Step(new List<int> { 60, 80, 100 }, (int)(Num(Obj(st, "sys"), "charge") ?? 100), dir);
                        Local(s2 => Sub(s2, "sys")["charge"] = next);
                        CommandCenterBridge.Run(new JsonObject { ["t"] = "charge", ["v"] = next });
                    }, L10n.Get("60Percent80Percent100PercentLowerIsKinder"));
                });
                AddCard(L10n.Get("PowerCard"), body =>
                {
                    if (_menuHome)
                        Row(body, L10n.Get("Sleep"), _ => "", () => { HideGameMenu(); if (!Services.Sleep.SleepCoordinator.Request()) PowerActions.Sleep(); }, null);
                    else
                        Row(body, L10n.Get("Sleep"), _ => "", () => { HideGameMenu(); CommandCenterBridge.Run(new JsonObject { ["t"] = "action", ["name"] = "sleep" }); }, null,
                            L10n.Get("TheGameStaysPausedWhileThePcSleeps"));
                    Row(body, L10n.Get("Restart"), _ => "", () => MenuAskPower(L10n.Get("RestartTheDevice"), L10n.Get("Restart"), PowerActions.Restart), null);
                    Row(body, L10n.Get("ShutDown"), _ => "", () => MenuAskPower(L10n.Get("ShutDownTheDevice"), L10n.Get("ShutDown"), PowerActions.ShutDown), null);
                    Row(body, L10n.Get("SwitchToDesktopMode"), _ => "", MenuAskDesktopMode, null, L10n.Get("LeaveXboxModeAndCloseScarlett"));
                    Row(body, L10n.Get("TaskManager"), _ => "", () => { HideGameMenu(); CommandCenterBridge.Run(new JsonObject { ["t"] = "action", ["name"] = "taskmgr" }); }, null);
                });
                AddCard("Scarlett", body =>
                {
                    if (_menuHome && DeviceProfile.IsLivingRoom)
                        Row(body, L10n.Get("RunningGames"), _ => "", () => OpenFromMenu(OpenRunningGames), null);
                    Row(body, L10n.Get("Settings"), _ => "", () => OpenFromMenu(OpenSettings), null);
                });
            }
            _menuBody!.Children.Add(new ScrollViewer { Content = cols, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        }
    }
}
