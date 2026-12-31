using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Scarlett.Models;
using Scarlett.Pages;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.System;

namespace Scarlett
{
    // Scarlett in a window on a living-room PC's desktop, and the way there and back: F11 or Alt+Enter, the button at the
    // window's top right, Settings. It is the same window as full screen, with a frame and a page of its own (WindowPage),
    // made when it is first shown and dropped again on the way back. The full screen page stays behind it, not drawn, and
    // is told it isn't in front, as it is behind a game: its pictures go, and its input stops, while Quick Resume, the
    // downloads and Quick access run on.
    public sealed partial class MainWindow
    {
        private const int DwmRoundCorners = 0 /* the system's own */, DwmBorderDefault = unchecked((int)0xFFFFFFFF);

        private WindowPage? _windowPage;
        /// <summary>Xbox mode took Scarlett out of its window: back to it when Xbox mode goes off.</summary>
        private bool _windowAfterXboxMode;
        /// <summary>A press of a controller is waited for while the window is in front, until the question was asked once.</summary>
        private ControllerInput? _windowPad;
        private bool _padAsked;

        private void InitWindowMode()
        {
            WindowMode.Switch = SwitchToWindow;
            WindowMode.OpenSettings = OpenSettingsWindow;
            Content.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnWindowKey), true);
            XboxMode.Changed += () =>
            {
                bool on = XboxMode.IsOn;
                DispatcherQueue.TryEnqueue(() => OnXboxModeForWindow(on));
            };
        }

        /// <summary>F11 and Alt+Enter: from one to the other.</summary>
        private void OnWindowKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.F11 && !(e.Key == VirtualKey.Enter && e.KeyStatus.IsMenuKeyDown)) return;
            if (e.KeyStatus.WasKeyDown || !WindowMode.Active && !WindowMode.Offered) return;
            e.Handled = true;
            if (WindowMode.Active) SwitchToFullScreen();
            // A start can go on while Home shows: nothing else there would say why the key does nothing.
            else if (!SwitchToWindow() && ShellPageControl is { Visibility: Visibility.Visible, LoadingScreenShown: false })
                ShellPageControl.ShowShellToast(L10n.Get("WindowNotNow"));
        }

        private void OnXboxModeForWindow(bool on)
        {
            if (_shuttingDown) return;
            if (on && WindowMode.Active)
            {
                DebugLogger.Log("[Window] Xbox mode is on: full screen");
                SwitchToFullScreen();
                _windowAfterXboxMode = true;
            }
            // Left outside Scarlett, DesktopMode has gone back to it already, or hidden Scarlett. This is Leave Xbox mode in Settings.
            else if (!on && !DesktopMode.Active) BackToWindow();
        }

        /// <summary>Back to the window Xbox mode took Scarlett out of. False when there is none, or something keeps full screen.</summary>
        private bool BackToWindow()
        {
            if (_shuttingDown || !_windowAfterXboxMode || !SwitchToWindow()) return false;
            _windowAfterXboxMode = false;
            return true;
        }

        /// <summary>Scarlett shows again on the desktop, from the background Xbox mode left it in: true when that is in its window.</summary>
        private bool ReturnsToWindow(string? tab)
        {
            bool wasInWindow = _windowAfterXboxMode;
            _windowAfterXboxMode = false;
            var data = SettingsStore.Data;
            return WindowModeRules.ReturnsToWindow(WindowMode.Offered, WindowModeRules.Read(data.OpensIn), data.LeftInWindow, wasInWindow, tab) && SwitchToWindow();
        }

        /// <summary>
        /// From full screen to the window. False, and nothing changed, where the window can't be had, or while something on
        /// screen needs full screen: a game starting, a menu over a game, a page of setup, a theme being tried, sleep.
        /// </summary>
        private bool SwitchToWindow()
        {
            if (WindowMode.Active) return true;
            string? inTheWay = !WindowMode.Offered ? "it isn't offered here" : _shuttingDown || _rebuilding ? "Scarlett is busy"
                : ShellPageControl.Visibility != Visibility.Visible ? "another page has the screen"
                : ShellPageControl.LaunchUnderWay ? "a game is starting" : ShellPageControl.GameMenuOverGame ? "the menu is over a game"
                : Surfaces.Themes.ThemeChange.TrialOn ? "a theme is being tried" : Services.Sleep.SleepCoordinator.Active ? "going to sleep" : null;
            if (inTheWay != null)
            {
                DebugLogger.Log($"[Window] not switching to the window: {inTheWay}");
                return false;
            }
            ShellPageControl.StandAside();
            ShowInWindow();
            App.ForceForeground();
            return true;
        }

        /// <summary>The window itself: its frame, its place and its page.</summary>
        private void ShowInWindow()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            WindowMode.Active = true;
            ShellPageControl.Visibility = Visibility.Collapsed;
            if (Content is Controls.InterfaceScaleHost host) host.Plain = true;
            if (_windowPage == null)
            {
                _windowPage = new WindowPage(_session, tab => SwitchToFullScreen(tab), OpenFullScreen, () => ((Surfaces.IShellHost)ShellPageControl).OpenStorageToFreeSpace());
                RootGrid.Children.Add(_windowPage);
            }
            _ownPresenterSwitch++;
            try
            {
                if (AppWindow.Presenter is not OverlappedPresenter) AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
                if (AppWindow.Presenter is OverlappedPresenter overlapped)
                {
                    overlapped.SetBorderAndTitleBar(true, true);
                    overlapped.IsResizable = overlapped.IsMaximizable = overlapped.IsMinimizable = true;
                    if (overlapped.State != OverlappedPresenterState.Restored) overlapped.Restore(false);
                    Decorate(window: true); // before the place, so nothing that goes wrong there leaves it with another title bar
                    var (place, scale) = WindowPlaceNow();
                    overlapped.PreferredMinimumWidth = (int)(WindowModeRules.MinWidth * scale);
                    overlapped.PreferredMinimumHeight = (int)(WindowModeRules.MinHeight * scale);
                    AppWindow.MoveAndResize(new RectInt32(place.X, place.Y, place.Width, place.Height));
                    if (SettingsStore.Data.WindowPlace?.Maximized == true) overlapped.Maximize();
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] its frame or place failed: {ex.Message}"); }
            finally { _ownPresenterSwitch--; }
            _windowPage.WatchTitleBar(AppWindow);
            NoteLeftIn(window: true);
            Activate();
            UpdateLauncherForeground();
            HomeGameHold.Look(); // a game held behind full screen goes on: the window never pauses one
            DebugLogger.Log($"[Window] in the window, {AppWindow.Size.Width} × {AppWindow.Size.Height} at {AppWindow.Position.X},{AppWindow.Position.Y}, "
                + $"after {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        }

        /// <summary>From the window to full screen, on the launcher display, optionally on a tab.</summary>
        private void SwitchToFullScreen(string? tab = null)
        {
            if (!WindowMode.Active) return;
            KeepWindowPlace();
            LeaveWindow();
            NoteLeftIn(window: false);
            _displayApplied = null; // the window may be on another display than full screen's
            ShowShell(tab);
            ShellPageControl.CatchUpAfterWindow();
            App.ForceForeground();
            DebugLogger.Log("[Window] full screen");
            _ = TidyAfterWindow();
        }

        private const int TidyAfterMs = 3000;

        /// <summary>
        /// What the window's page used is given back once full screen is up, not whenever memory next runs short. In the
        /// background, as in ShellPage.TrimForRest: a blocking collection would stop the controller and the keyboard hooks.
        /// </summary>
        private static async Task TidyAfterWindow()
        {
            await Task.Delay(TidyAfterMs);
            if (WindowMode.Active) return;
            await Task.Run(async () =>
            {
                // Twice: the page's controls let go of what they hold only once the first round has finished them.
                for (int round = 0; round < 2; round++)
                {
                    int done = GC.CollectionCount(2);
                    GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: false);
                    for (int i = 0; i < 100 && GC.CollectionCount(2) == done; i++) await Task.Delay(50);
                    GC.WaitForPendingFinalizers();
                }
            });
        }

        /// <summary>Full screen, then a game's page there.</summary>
        private void OpenFullScreen(Action<ShellPage> then)
        {
            SwitchToFullScreen();
            then(ShellPageControl);
        }

        private void LeaveWindow()
        {
            StopWindowPad();
            CloseSettingsWindow();
            if (_windowPage is { } page)
            {
                page.Close();
                RootGrid.Children.Remove(page);
                _windowPage = null;
            }
            Decorate(window: false);
            if (Content is Controls.InterfaceScaleHost host) host.Plain = false;
            if (AppWindow.Presenter is OverlappedPresenter overlapped)
            {
                _ownPresenterSwitch++;
                try
                {
                    overlapped.PreferredMinimumWidth = overlapped.PreferredMinimumHeight = null;
                    UseBorderlessOverlapped();
                }
                finally { _ownPresenterSwitch--; }
            }
            WindowMode.Active = false;
        }

        /// <summary>Windows' own window look (rounded corners, its border, its animations) and Scarlett's title bar in it, or none of it.</summary>
        private void Decorate(bool window)
        {
            int corners = window ? DwmRoundCorners : DwmSquareCorners, border = window ? DwmBorderDefault : DwmColorNone, still = window ? 0 : 1;
            DwmSetWindowAttribute(_hwnd, DwmCornerPreference, ref corners, sizeof(int));
            DwmSetWindowAttribute(_hwnd, DwmBorderColor, ref border, sizeof(int));
            DwmSetWindowAttribute(_hwnd, DwmTransitionsForceDisabled, ref still, sizeof(int));
            AppWindow.TitleBar.ExtendsContentIntoTitleBar = window;
            if (window) ColourTitleBar(AppWindow.TitleBar);
        }

        /// <summary>Windows' own three buttons, in the theme's colours over the page.</summary>
        private static void ColourTitleBar(AppWindowTitleBar bar)
        {
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;
            bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = Palette.Text;
            bar.ButtonInactiveForegroundColor = Palette.TextDim;
            bar.ButtonHoverBackgroundColor = Palette.SurfaceRaised;
            bar.ButtonPressedBackgroundColor = Palette.SurfaceFocused;
        }

        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        private static double ScaleOf(DisplayArea display) =>
            GetDpiForMonitor(Win32Interop.GetMonitorFromDisplayId(display.DisplayId), 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;

        private static ScreenBox Box(RectInt32 r) => new(r.X, r.Y, r.Width, r.Height);

        /// <summary>Where the window goes now (<see cref="WindowModeRules.Place"/>), and the scale of the display it lands on.</summary>
        private (ScreenBox Place, double Scale) WindowPlaceNow()
        {
            var saved = SettingsStore.Data.WindowPlace;
            var on = saved is { Width: > 0, Height: > 0 }
                ? DisplayArea.GetFromRect(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height), DisplayAreaFallback.Primary) : DisplayArea.Primary;
            double scale = ScaleOf(on);
            // By number: going through the list with foreach or Select fails in the Windows App SDK ("Specified cast is not valid").
            var displays = DisplayArea.FindAll();
            var boxes = new List<ScreenBox>(displays.Count);
            for (int i = 0; i < displays.Count; i++) boxes.Add(Box(displays[i].WorkArea));
            return (WindowModeRules.Place(saved, boxes, Box(DisplayArea.Primary.WorkArea), scale), scale);
        }

        /// <summary>Notes the window's place, before it goes. The size it has when not maximised is kept with a maximised one.</summary>
        private void KeepWindowPlace()
        {
            if (!WindowMode.Active || AppWindow.Presenter is not OverlappedPresenter overlapped) return;
            var data = SettingsStore.Data;
            if (overlapped.State == OverlappedPresenterState.Minimized) return;
            bool maximized = overlapped.State == OverlappedPresenterState.Maximized;
            if (maximized && data.WindowPlace is { } before) before.Maximized = true;
            else
                data.WindowPlace = new WindowPlace
                {
                    X = AppWindow.Position.X, Y = AppWindow.Position.Y, Width = AppWindow.Size.Width, Height = AppWindow.Size.Height, Maximized = maximized,
                };
        }

        private static void NoteLeftIn(bool window)
        {
            SettingsStore.Data.LeftInWindow = window;
            SettingsStore.Save();
        }

        /// <summary>
        /// The window's X or Alt+F4: asks first while a game runs or is suspended. True when the question holds the close up.
        /// </summary>
        private bool AskBeforeClosing()
        {
            if (!WindowMode.Active || _windowPage is not { } page) return false;
            bool open = QuickResume.HasSuspendedGames || PowerService.RunningGames().Length > 0 || Services.Streaming.StreamSession.Open;
            if (WindowModeRules.OnClose(open) == WindowClose.Close)
            {
                KeepWindowPlace();
                SettingsStore.Save();
                return false;
            }
            page.Ask(L10n.Get("CloseScarlettQuestion"), L10n.Get("WindowCloseGamesOpen"), L10n.Get("CloseScarlett"), L10n.Get("Cancel"), () =>
            {
                KeepWindowPlace();
                SettingsStore.Save();
                CloseWithWindows("the player closed the window with a game open");
            });
            return true;
        }

        // ── A controller picked up while the window is in front ─────────

        /// <summary>The first press of a controller asks once whether to go full screen; it moves nothing in the window itself.</summary>
        private void WatchWindowPad(bool inFront)
        {
            if (!WindowMode.Active || !inFront || _padAsked) { _windowPad?.Stop(); return; }
            if (_windowPad == null)
            {
                _windowPad = new ControllerInput(DispatcherQueue);
                _windowPad.Pressed += OnWindowPad;
            }
            _windowPad.Start();
        }

        private void OnWindowPad(PadButton button)
        {
            if (!WindowMode.Active || _windowPage is not { } page) return;
            if (page.Asking)
            {
                if (button == PadButton.A) page.Answer(true);
                else if (button == PadButton.B) page.Answer(false);
                return;
            }
            if (_padAsked) return;
            _padAsked = true;
            page.Ask(L10n.Get("WindowControllerQuestion"), L10n.Get("WindowControllerDetail"), L10n.Get("WindowFullScreen"), L10n.Get("WindowStay"),
                () => SwitchToFullScreen(), () => _windowPad?.Stop());
        }

        private void StopWindowPad()
        {
            _windowPad?.Dispose();
            _windowPad = null;
        }
    }
}
