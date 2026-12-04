using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using WinRT.Interop;

namespace Scarlett
{
    /// <summary>
    /// Scarlett's one window: full screen, borderless. Shows the launcher (ShellPage), or the setup screen
    /// (SetupPage) when Xbox mode isn't ready for Scarlett yet.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int command);

        private const int DwmCornerPreference = 33, DwmSquareCorners = 1;
        private const int DwmTransitionsForceDisabled = 3;

        private readonly IntPtr _hwnd;
        private readonly GameControllerMapping _controllerMapping;
        private readonly DispatcherQueueTimer _menuShortcut;
        private long? _menuHeldSince;
        private bool _menuShortcutFired;
        private bool _shuttingDown;
        private bool _menuOpening;
        private bool _leaving;

        public MainWindow()
        {
            InitializeComponent();

            if (AppWindow.Presenter is OverlappedPresenter overlapped)
            {
                overlapped.SetBorderAndTitleBar(false, false);
                overlapped.IsResizable = false;
                overlapped.IsMinimizable = false;
            }
            AppWindow.SetIcon(System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "Assets", "AppIcon.ico"));

            _hwnd = WindowNative.GetWindowHandle(this);
            App.MainHwnd = _hwnd;
            int square = DwmSquareCorners;
            DwmSetWindowAttribute(_hwnd, DwmCornerPreference, ref square, sizeof(int));
            // No open / restore animation: Scarlett appears in place (the in-game menu does its own fade).
            int noTransitions = 1;
            DwmSetWindowAttribute(_hwnd, DwmTransitionsForceDisabled, ref noTransitions, sizeof(int));

            ForegroundMonitor.Start(DispatcherQueue);
            ForegroundMonitor.Changed += UpdateLauncherForeground;
            Activated += (_, _) => UpdateLauncherForeground();
            _menuShortcut = DispatcherQueue.CreateTimer();
            _menuShortcut.Interval = TimeSpan.FromMilliseconds(50);
            _menuShortcut.Tick += (_, _) => PollMenuShortcut();
            SettingsStore.Changed += OnSettingsChanged;
            _controllerMapping = new GameControllerMapping(DispatcherQueue, () => ShellPageControl.GameMenuOpen);
            ClipRecorder.Start();
            Services.Library.PlayStats.Start(DispatcherQueue);

            SetupPageControl.ReturnToDesktopRequested += (_, _) => LeaveToDesktop();
            ShellPageControl.ExitToDesktopRequested += (_, _) => LeaveToDesktop();
            OnboardingPageControl.Completed += FinishOnboarding;
            AppWindow.Closing += (_, _) => ShutDown();

            AllyButtons.Pressed += OnAllyButton;
            CommandCenterBridge.MenuRequested += OnWidgetMenuRequested;
            AllyButtons.Start();
        }

        /// <summary>Show the launcher, optionally on a tab ("home", "library", ...).</summary>
        public void ShowShell(string? tab = null)
        {
            PrepareFullScreen();
            SetupPageControl.Hide();
            if (!SettingsStore.Data.OnboardingCompleted)
            {
                ShellPageControl.Visibility = Visibility.Collapsed;
                OnboardingPageControl.Show();
                return;
            }

            tab ??= App.StartTab;
            App.StartTab = null;
            OnboardingPageControl.Hide();
            ShellPageControl.Visibility = Visibility.Visible;
            ShellPageControl.Activate();
            if (tab != null) ShellPageControl.GoTo(tab);
            UpdateLauncherForeground();
            UpdateMenuShortcut();
        }

        private void UpdateLauncherForeground()
        {
            ShellPageControl.SetLauncherForeground(GameSession.IsForeground(_hwnd));
            if (!_shuttingDown) DesktopPowerPlans.Update();
        }

        private void OnSettingsChanged() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_shuttingDown) return;
            UpdateMenuShortcut();
            DesktopPowerPlans.Update();
        });

        private void UpdateMenuShortcut()
        {
            bool enabled = !_shuttingDown && DeviceProfile.IsLivingRoom
                && SettingsStore.Data.OnboardingCompleted && SettingsStore.Data.InGameMenu;
            if (enabled == _menuShortcut.IsRunning) return;
            if (enabled)
            {
                _menuShortcutFired = true; // ignore a chord already held when the shortcut is enabled
                _menuShortcut.Start();
            }
            else
            {
                _menuShortcut.Stop();
                _menuHeldSince = null;
                BackgroundGamepad.SetShortcutActive(false);
            }
        }

        private void PollMenuShortcut()
        {
            bool inGame = !GameSession.IsForeground(_hwnd) || ShellPageControl.GameMenuOpen;
            BackgroundGamepad.SetShortcutActive(inGame);
            if (!inGame)
            {
                _menuHeldSince = null;
                return;
            }
            if (!ControllerInput.IsMenuChordDown())
            {
                _menuHeldSince = null;
                _menuShortcutFired = false;
                return;
            }
            if (_menuShortcutFired) return;
            long now = Environment.TickCount64;
            _menuHeldSince ??= now;
            if (now - _menuHeldSince.Value < 500) return;
            _menuShortcutFired = true;
            HandleMenuRequest(openWidgetInLauncher: false);
        }

        private void FinishOnboarding()
        {
            App.StartTab = null;
            ShellPageControl.ApplyOnboardingPreferences(OnboardingPageControl.EpicLinked);
            ShowShell("home");
        }

        private void PrepareFullScreen()
        {
            if (AppWindow.Presenter?.Kind != AppWindowPresenterKind.FullScreen)
                AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            Activate();
        }

        /// <summary>Explain what's missing before Scarlett can be the Xbox mode home screen.</summary>
        public void ShowSetup(XboxModeProblem problem)
        {
            ShellPageControl.Deactivate();
            ShellPageControl.Visibility = Visibility.Collapsed;
            OnboardingPageControl.Hide();
            PrepareFullScreen();
            SetupPageControl.Show(problem);
        }

        /// <summary>Windows relaunched the home app, or Game Bar's Home / Library was pressed, while we're running.</summary>
        public void Reactivate(string? tab = null)
        {
            if (SettingsStore.Data.OnboardingCompleted && !XboxMode.IsOn && !DeviceProfile.IsLivingRoom
                && XboxMode.Problem() is var problem && problem != XboxModeProblem.None)
            {
                ShowSetup(problem);
                return;
            }
            ShowShell(tab);
        }

        /// <summary>Stop everything that polls or owns windows; called before the process exits.</summary>
        public void ShutDown()
        {
            if (_shuttingDown) return;
            _shuttingDown = true;
            SettingsStore.Changed -= OnSettingsChanged;
            AllyButtons.Pressed -= OnAllyButton;
            CommandCenterBridge.MenuRequested -= OnWidgetMenuRequested;
            _menuShortcut.Stop();
            BackgroundGamepad.SetShortcutActive(false);
            DesktopPowerPlans.Restore();
            ShellPageControl.CloseGameMenuWindow();
            ShellPageControl.CloseLoadingSurface();
            ShellPageControl.Deactivate();
            SetupPageControl.Hide();
            OnboardingPageControl.Hide();
            _controllerMapping.Dispose();
            ForegroundMonitor.Changed -= UpdateLauncherForeground;
            ForegroundMonitor.Stop();
        }

        /// <summary>Leave Xbox mode if it's on (Windows asks the user to confirm), then quit.</summary>
        private async void LeaveToDesktop()
        {
            if (_leaving) return;
            _leaving = true;
            try
            {
                if (XboxMode.IsOn && !await LeaveXboxModeAsync()) return; // the user chose to stay
                ShutDown();
                ShowWindow(_hwnd, 0 /* SW_HIDE */);
                App.ExitApp();
            }
            finally { _leaving = false; }
        }

        private static async Task<bool> LeaveXboxModeAsync()
        {
            var off = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Check() { if (!XboxMode.IsOn) off.TrySetResult(true); }
            XboxMode.Changed += Check;
            try
            {
                XboxMode.Leave();
                var finished = await Task.WhenAny(off.Task, Task.Delay(TimeSpan.FromSeconds(30)));
                return finished == off.Task;
            }
            finally { XboxMode.Changed -= Check; }
        }

        // ── ROG Xbox Ally buttons ─────────────────────────────────────────────

        private void OnAllyButton(byte code)
        {
            if (!SettingsStore.Data.OnboardingCompleted) return;
            // With Scarlett in charge of performance, the Command Center button opens Scarlett's Command Center
            // widget in Game Bar (which also sits in Armoury Crate's old spot, left of Home).
            if (code == AllyButtons.CommandCenterPress && PowerService.ScarlettControl)
            {
                DispatcherQueue.TryEnqueue(() => HandleMenuRequest(openWidgetInLauncher: true));
                return;
            }

            // The Ally's Library button opens Scarlett's Library. Other apps may react to the same press and
            // grab the screen, so take the foreground back a moment later too.
            if (code != AllyButtons.LibraryPress && code != AllyButtons.LegacyAcPress) return;
            App.ShowTabFromRedirect("library");
            _ = Task.Delay(700).ContinueWith(_ => App.ShowTabFromRedirect("library"));
        }

        private void OnWidgetMenuRequested()
        {
            if (DeviceProfile.IsLivingRoom) HandleMenuRequest(openWidgetInLauncher: false);
            else OnAllyButton(AllyButtons.CommandCenterPress);
        }

        private void HandleMenuRequest(bool openWidgetInLauncher)
        {
            if (!SettingsStore.Data.OnboardingCompleted || _shuttingDown) return;
            if (SettingsStore.Data.InGameMenu)
            {
                if (GameSession.IsForeground(_hwnd) && ShellPageControl.TryOpenTourMenu()) return;
                if (ShellPageControl.GameMenuOpen) { ShellPageControl.ResumeFromMenu(); return; }
                if (ShellPageControl.GameStarting) return;
                var target = LaunchMonitor.Foreground;
                var game = PowerService.GameForForegroundProcess(GameSession.ForegroundProcessId);
                if (game != null && target == LaunchMonitor.Foreground) { OpenGameMenu(game, target); return; }
            }
            if (openWidgetInLauncher) OpenWidget();
        }

        private static void OpenWidget()
        {
            var uri = ArmouryCrateServices.WidgetUri;
            DebugLogger.Log($"[AllyButtons] Command Center -> {uri}");
            // Opened through the shell (like Start-Process), which Game Bar accepts; Launcher.LaunchUriAsync didn't.
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { DebugLogger.Log($"[AllyButtons] widget launch failed: {ex.Message}"); App.ShowTabFromRedirect("system"); }
        }

        private async void OpenGameMenu(Game game, IntPtr hwnd)
        {
            if (_menuOpening) return;
            _menuOpening = true;
            bool paused = false;
            bool allowFreeze = false;
            try
            {
                if (SettingsStore.Data.InGameMenuPause)
                    (paused, allowFreeze) = await Task.Run(() =>
                    {
                        if (!GameSession.IsForeground(hwnd)) return (false, false);
                        if (QuickResume.Blocker(game) == null) return (false, true);
                        GameSession.TapKey(GameSession.VkEscape);
                        return (true, false);
                    });
                if (!GameSession.IsForeground(hwnd)) return;
                ShellPageControl.OpenGameMenu(game, hwnd, paused, allowFreeze);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[GameMenu] open failed: {ex}");
                if (paused && GameSession.IsForeground(hwnd)) await Task.Run(() => GameSession.TapKey(GameSession.VkEscape));
            }
            finally { _menuOpening = false; }
        }
    }
}
