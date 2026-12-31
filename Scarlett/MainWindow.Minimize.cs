using Scarlett.Services;
using System;
using System.Runtime.InteropServices;

namespace Scarlett
{
    // Scarlett's full-screen window on the desktop's taskbar (DesktopMode): minimized by Scarlett or by Windows (a click on
    // the taskbar, Win + D, Win + M), it keeps running there, and opened again it is back. The taskbar and Win + M only
    // minimize a window with a minimize box, which AppWindow's full-screen presenter takes off with every change of style,
    // so it is put back as the change goes by; with no title bar nothing of it shows. In Xbox mode, and where minimized
    // Scarlett wouldn't keep running (a living-room PC, setup), the window has none, as before.
    public sealed partial class MainWindow
    {
        private const int MinimizeBox = 0x00020000 /* WS_MINIMIZEBOX */;
        private const int SwHide = 0, SwMinimize = 6;

        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

        private bool _minimizeBox;
        /// <summary>The window is on the taskbar, as its last size message said. Not during its frame pace reset (MainWindow.FramePace).</summary>
        private bool _minimized;

        /// <summary>The window has its minimize box while Windows may minimize it (<see cref="DesktopMode.MayMinimize"/>). Cheap when nothing changed.</summary>
        private void UpdateMinimizeBox()
        {
            if (_shuttingDown) return;
            bool wanted = DesktopMode.MayMinimize;
            if (wanted == _minimizeBox) return;
            _minimizeBox = wanted; // first: KeepMinimizeBox reads it as the style changes
            int style = GetWindowLong(_hwnd, GwlStyle);
            SetWindowLong(_hwnd, GwlStyle, wanted ? style | MinimizeBox : style & ~MinimizeBox);
        }

        /// <summary>The window's style is about to change (WM_STYLECHANGING, after AppWindow had its say): the minimize box stays in it.</summary>
        private void KeepMinimizeBox(IntPtr wParam, IntPtr lParam)
        {
            if (!_minimizeBox || unchecked((int)wParam.ToInt64()) != GwlStyle || lParam == IntPtr.Zero) return;
            // STYLESTRUCT: the old style, then the new one, which this may still change.
            Marshal.WriteInt32(lParam, 4, Marshal.ReadInt32(lParam, 4) | MinimizeBox);
        }

        /// <summary>The window was sized (WM_SIZE): on its way to the taskbar or back, DesktopMode looks once the message is over.</summary>
        private void OnWindowSized(bool minimized)
        {
            if (_paceResetting || minimized == _minimized) return;
            _minimized = minimized;
            DispatcherQueue.TryEnqueue(() => { if (!_shuttingDown) DesktopMode.WindowMoved(); });
        }

        /// <summary>How long the taskbar gets to open the window it just gave the focus to, as it does on the second click.</summary>
        private static readonly TimeSpan TaskbarOpens = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// Scarlett got the focus from a window of thread <paramref name="from"/> (WM_ACTIVATEAPP). From the taskbar while
        /// minimized, the window is opened shortly if Windows doesn't (<see cref="DesktopMode.OpensFromTaskbar"/>).
        /// </summary>
        private async void OpenIfFromTaskbar(uint from)
        {
            if (!DesktopMode.Active || !IsIconic(_hwnd) || !IsTaskbarThread(from)) return;
            await System.Threading.Tasks.Task.Delay(TaskbarOpens);
            if (_shuttingDown || !DesktopMode.OpensFromTaskbar(IsIconic(_hwnd), GameSession.IsForeground(_hwnd))) return;
            ShowWindow(_hwnd, SwRestore);
        }

        /// <summary>The thread has a taskbar, the main one or another display's.</summary>
        private static bool IsTaskbarThread(uint thread)
        {
            if (thread == 0) return false;
            foreach (var name in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (var bar = FindWindowEx(IntPtr.Zero, IntPtr.Zero, name, null); bar != IntPtr.Zero; bar = FindWindowEx(IntPtr.Zero, bar, name, null))
                    if (GetWindowThreadProcessId(bar, IntPtr.Zero) == thread) return true;
            return false;
        }

        // ── Desktop mode's window (DesktopMode decides) ──

        bool IDesktopModeHost.Minimized => IsIconic(_hwnd) || !IsWindowVisible(_hwnd);

        void IDesktopModeHost.XboxModeNoted()
        {
            UpdateMinimizeBox();
            UpdateDesktopRows();
        }

        private DesktopPowerRow? _desktopRows;

        /// <summary>Settings, left open, offers what applies now: Switch to desktop mode in Xbox mode, Minimize Scarlett on the desktop.</summary>
        private void UpdateDesktopRows()
        {
            if (_shuttingDown || DesktopMode.Active) return; // not on screen: once it is back (ShowShellOn)
            var rows = DesktopMode.PowerRow;
            if (rows == _desktopRows) return;
            _desktopRows = rows;
            ShellPageControl.RebuildSettings();
        }

        void IDesktopModeHost.MinimizeForDesktop()
        {
            LeaveTheScreen();
            // Not in front, it goes without handing the focus on: a game or an app has it.
            if (!IsIconic(_hwnd)) ShowWindow(_hwnd, GameSession.IsForeground(_hwnd) ? SwMinimize : SwShowMinNoActive);
            if (!IsIconic(_hwnd))
            {
                DebugLogger.Log("[DesktopMode] the window could not be minimized; hiding it");
                ShowWindow(_hwnd, SwHide);
            }
            HomeGameHold.Look(); // a game held behind Scarlett goes on
            UpdateLauncherForeground(); // Home idles: nothing of it is on screen
        }

        void IDesktopModeHost.HideForClosing()
        {
            LeaveTheScreen();
            ShowWindow(_hwnd, SwHide);
            UpdateLauncherForeground();
        }

        /// <summary>
        /// The close question goes, and a menu closes as it does for an action (a game under it keeps the screen, still
        /// paused); everything else runs on. Minimized by Windows already (Win + D takes every window), a menu just goes:
        /// the game under it isn't brought back over the desktop.
        /// </summary>
        private void LeaveTheScreen()
        {
            ShellPageControl.DropCloseQuestion();
            if (!ShellPageControl.GameMenuOpen) return;
            if (IsIconic(_hwnd)) ShellPageControl.CloseMenu();
            else ShellPageControl.ResumeFromMenu(unpause: false);
        }
    }
}
