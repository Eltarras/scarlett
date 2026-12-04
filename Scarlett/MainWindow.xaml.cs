using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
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
            _controllerMapping = new GameControllerMapping(DispatcherQueue, () => ShellPageControl.GameMenuOpen);
            ClipRecorder.Start();
            Services.Library.PlayStats.Start(DispatcherQueue);

            SetupPageControl.ReturnToDesktopRequested += (_, _) => LeaveToDesktop();
            ShellPageControl.ExitToDesktopRequested += (_, _) => LeaveToDesktop();
            OnboardingPageControl.Completed += FinishOnboarding;
            AppWindow.Closing += (_, _) => ShutDown();

            AllyButtons.Pressed += OnAllyButton;
            CommandCenterBridge.MenuRequested += () => AllyButtons.Simulate(AllyButtons.CommandCenterPress);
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
        }

        private void UpdateLauncherForeground() => ShellPageControl.SetLauncherForeground(GameSession.IsForeground(_hwnd));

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
            // A dev preview runs on the desktop of whatever PC it's on, so Xbox mode's state there says nothing.
            if (SettingsStore.Data.OnboardingCompleted && !XboxMode.IsOn && !DevPreview.Active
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
            // On a Legion Go the two Legion buttons belong to Legion Space while it runs: it opens itself on them,
            // and Scarlett taking the screen right after would fight it. They are Scarlett's once it is in control.
            if (LegionModel.Current != null && !PowerService.ScarlettControl) return;
            // With Scarlett in charge of performance, the Command Center button opens Scarlett's Command Center
            // widget in Game Bar (which also sits in Armoury Crate's old spot, left of Home).
            if (code == AllyButtons.CommandCenterPress && PowerService.ScarlettControl)
            {
                // While a game is running it opens Scarlett's full-screen in-game menu instead (pressed again: resume).
                if (SettingsStore.Data.InGameMenu)
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (GameSession.IsForeground(App.MainHwnd) && ShellPageControl.TryOpenTourMenu()) return;
                        if (ShellPageControl.GameMenuOpen) { ShellPageControl.ResumeFromMenu(); return; }
                        if (ShellPageControl.GameStarting) return;
                        if (PowerService.GameForForegroundProcess(GameSession.ForegroundProcessId) is { } game) { OpenGameMenu(game); return; }
                        OpenWidget();
                    });
                    return;
                }
                OpenWidget();
                return;
            }

            // The Ally's Library button opens Scarlett's Library. Other apps may react to the same press and
            // grab the screen, so take the foreground back a moment later too.
            if (code != AllyButtons.LibraryPress && code != AllyButtons.LegacyAcPress) return;
            App.ShowTabFromRedirect("library");
            _ = Task.Delay(700).ContinueWith(_ => App.ShowTabFromRedirect("library"));
        }

        private static void OpenWidget()
        {
            var uri = ArmouryCrateServices.WidgetUri;
            DebugLogger.Log($"[AllyButtons] Command Center -> {uri}");
            // Opened through the shell (like Start-Process), which Game Bar accepts; Launcher.LaunchUriAsync didn't.
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { DebugLogger.Log($"[AllyButtons] widget launch failed: {ex.Message}"); App.ShowTabFromRedirect("system"); }
        }

        private async void OpenGameMenu(Models.Game game)
        {
            if (_menuOpening) return;
            _menuOpening = true;
            var hwnd = LaunchMonitor.Foreground;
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
