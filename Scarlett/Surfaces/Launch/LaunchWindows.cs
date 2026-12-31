using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The windows <see cref="LaunchPlacement"/> moves: the game page, which is the loading screen, in a window of its own or
    /// in Scarlett's, and the other programs' windows around it. It decides nothing.
    /// </summary>
    internal sealed class LaunchWindows : ILaunchWindows, IDisposable
    {
        private readonly IShellHost _host;
        private readonly Grid _root, _page;
        private GameSurfaceWindow? _surface;
        private int _pageIndex = -1;

        /// <param name="root">Where the page is in Scarlett's window.</param>
        public LaunchWindows(IShellHost host, Grid root, Grid page)
        {
            _host = host;
            _root = root;
            _page = page;
        }

        public IntPtr Main => App.MainHwnd;
        public IntPtr Surface => _pageIndex >= 0 && _surface != null ? _surface.Handle : IntPtr.Zero;
        public bool SurfaceOnScreen => _surface?.IsOnScreen == true;
        public IntPtr Foreground => LaunchMonitor.Foreground;
        public DateTime Now => DateTime.UtcNow;

        public bool SurfaceFits
        {
            get
            {
                if (_surface == null || DevPreview.DemoBounds != null) return true;
                var display = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(Main), DisplayAreaFallback.Nearest).OuterBounds;
                var bounds = _surface.Bounds;
                return (bounds.X, bounds.Y, bounds.Width, bounds.Height) == (display.X, display.Y, display.Width, display.Height);
            }
        }

        public bool OpenSurface()
        {
            try
            {
                if (_surface == null)
                {
                    _surface = new GameSurfaceWindow();
                    // A tap or click on it puts it in front all the same. It is Scarlett then, not a dialog: otherwise the
                    // controller would work as a mouse on it.
                    ScarlettScreens.Add(_surface.Handle);
                }
                _pageIndex = _root.Children.IndexOf(_page);
                _root.Children.RemoveAt(_pageIndex);
                _surface.Content = _page;
                ClipRecorder.LoadingOver = true;
                _host.RefreshPresentation();
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Launch] loading surface unavailable: {ex.Message}");
                CloseSurface();
                return false;
            }
        }

        public void CloseSurface()
        {
            if (_pageIndex < 0) return;
            ClipRecorder.LoadingOver = false;
            _surface?.Hide();
            if (_surface != null) _surface.Content = null;
            if (!_root.Children.Contains(_page)) _root.Children.Insert(_pageIndex, _page);
            _pageIndex = -1;
            _host.RefreshPresentation();
        }

        public void ShowSurface() => _surface?.ShowOver(Main);

        public void HideSurface() => _surface?.Hide();

        public void PutSurfaceBehind(IntPtr window) => _surface?.StepBehind(window);

        public void KeepMainOnTop(bool on)
        {
            if (App.KeepOnTop == on) return;
            App.KeepOnTop = on;
            LaunchMonitor.SetTopmost(Main, on);
        }

        public void LockForeground(bool locked) => LaunchMonitor.LockForeground(locked);

        public void SetTopmost(IntPtr window, bool topmost) => LaunchMonitor.SetTopmost(window, topmost);

        public void BringToFront(IntPtr window) => LaunchMonitor.BringToFront(window);

        public void TakeFront()
        {
            LaunchMonitor.BringToFront(Main);
            if (LaunchMonitor.Foreground != Main) App.ForceForeground();
        }

        public bool PutUp(IntPtr window) => LaunchMonitor.Surface(window);

        public void LetDown(IntPtr window) => LaunchMonitor.Unsurface(window);

        public void PushBack(IEnumerable<IntPtr> windows) => LaunchMonitor.PushBehind(windows);

        public void RaiseOverCover(IntPtr window) => LaunchMonitor.KeepLoadingAboveCover(window);

        public bool IsAlive(IntPtr window) => LaunchMonitor.IsAlive(window);

        public bool IsCloaked(IntPtr window) => LaunchMonitor.IsCloaked(window);

        public bool SameProgram(IntPtr a, IntPtr b) => LaunchMonitor.SameProcess(a, b);

        public void KeepQuickMenuOnTop() => _host.KeepQuickMenuOnTop();

        // A launcher in the game's folder counts as the game, and may need the pointer; so may where Steam asks.
        public void PlaceChanged() => DesktopControlsService.LoadingScreenChanged();

        public void Dispose()
        {
            CloseSurface();
            _surface?.Dispose();
            _surface = null;
        }
    }
}
