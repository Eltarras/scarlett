using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Scarlett.Models;
using Scarlett.Services;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace Scarlett.Controls
{
    /// <summary>A native, non-activating popup with WinUI content. The game stays in the foreground.</summary>
    internal sealed class GameSurfaceWindow : IDisposable
    {
        private const string ClassName = "ScarlettGameSurface";
        private const uint Popup = 0x80000000;
        private const uint Topmost = 0x00000008, ToolWindow = 0x00000080, NoRedirectionBitmap = 0x00200000, NoActivate = 0x08000000;
        private const uint Layered = 0x00080000, Transparent = 0x00000020;
        private const uint ShowWindowFlag = 0x0040, NoActivateFlag = 0x0010;
        private static readonly IntPtr TopmostWindow = new(-1);
        private static readonly WindowProc Procedure = OnWindowMessage;
        private static bool _registered;

        private readonly DesktopWindowXamlSource _source;
        // The overlay is drawn at the same interface size as the launcher, for the display the game is on.
        private readonly Microsoft.UI.Xaml.Controls.Border _frame = new();
        private readonly InterfaceScaleHost _host = new();
        private readonly IntPtr _hwnd;

        /// <param name="clickThrough">
        /// Clicks and touches pass through to the window below (the game): for something that is only looked at, like the
        /// achievement pop-up. A layered, transparent window, drawn fully opaque.
        /// </param>
        public GameSurfaceWindow(bool clickThrough = false)
        {
            var instance = GetModuleHandle(null);
            if (!_registered)
            {
                var windowClass = new WindowClass
                {
                    Procedure = Procedure,
                    Instance = instance,
                    Cursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)), // IDC_ARROW
                    Name = ClassName,
                };
                if (RegisterClass(ref windowClass) == 0) throw new Win32Exception();
                _registered = true;
            }

            _hwnd = CreateWindowEx(NoActivate | NoRedirectionBitmap | ToolWindow | Topmost | (clickThrough ? Layered | Transparent : 0), ClassName, "Scarlett game overlay", Popup,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) throw new Win32Exception();
            try
            {
                // A layered window shows nothing until it is given an opacity.
                if (clickThrough && !SetLayeredWindowAttributes(_hwnd, 0, 255, 0x2 /* LWA_ALPHA */)) throw new Win32Exception();
                int disableTransitions = 1;
                DwmSetWindowAttribute(_hwnd, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, ref disableTransitions, sizeof(int));
                _source = new DesktopWindowXamlSource();
                _source.Initialize(Win32Interop.GetWindowIdFromWindow(_hwnd));
                _host.Children.Add(_frame);
                _source.Content = _host;
                PointerHider.Watch(_host);
            }
            catch
            {
                DestroyWindow(_hwnd);
                throw;
            }
        }

        /// <summary>
        /// The display's mode or scaling changed (WM_DISPLAYCHANGE, WM_DPICHANGED; a game switching resolution, or the
        /// screen coming back after sleep). A surface covering a display is sized for the mode it was shown in, so
        /// whoever shows one fits it again. Raised on the thread that made the windows (the UI thread), once per surface.
        /// </summary>
        public static event Action? DisplayChanged;

        /// <summary>Where <see cref="ShowOver"/> last put the window, in physical pixels.</summary>
        public RectInt32 Bounds { get; private set; }

        public UIElement? Content { get => _frame.Child; set => _frame.Child = value; }
        public IntPtr Handle => _hwnd;
        public bool IsOnScreen => !LaunchMonitor.IsCloaked(_hwnd) && LaunchMonitor.IsAlive(_hwnd);

        public void ShowOver(IntPtr targetWindow)
        {
            var display = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(targetWindow), DisplayAreaFallback.Nearest);
            RectInt32 bounds = Services.DevPreview.DemoBounds ?? display.OuterBounds;
            Bounds = bounds;
            if (_host.ScaleBasis != null) { _host.ScaleBasis = null; _host.InvalidateMeasure(); }
            // Prepare the native and XAML bounds while hidden. Showing changes only z-order and visibility.
            SetWindowPos(_hwnd, TopmostWindow, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoActivateFlag);
            _source.SiteBridge.MoveAndResize(new RectInt32(0, 0, bounds.Width, bounds.Height));
            _source.SiteBridge.Show();
            SetWindowPos(_hwnd, TopmostWindow, 0, 0, 0, 0, ShowWindowFlag | NoActivateFlag | 0x0001 | 0x0002);
            PointerHider.WindowShown("game overlay");
        }

        /// <summary>
        /// Show a pop-up <paramref name="width"/> × <paramref name="height"/> (Scarlett's design units) at one of
        /// <see cref="Services.Library.AchievementPopupLook.Positions"/> on the display the game is on, <paramref name="edge"/>
        /// units from the top or bottom and <paramref name="side"/> from the left or right: the size it would have in a
        /// Scarlett window filling that display, so it follows the Interface size and the display's scaling as everything
        /// else does.
        /// </summary>
        public void ShowPopup(IntPtr targetWindow, double width, double height, string position, double edge, double side)
        {
            var display = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(targetWindow), DisplayAreaFallback.Nearest);
            RectInt32 bounds = Services.DevPreview.DemoBounds ?? display.OuterBounds;
            double dpi = GetDpiForMonitor(MonitorFromWindow(targetWindow, 2 /* MONITOR_DEFAULTTONEAREST */), 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _) == 0 && dpiX > 0 ? dpiX / 96.0 : 1;
            var basis = new Windows.Foundation.Size(bounds.Width / dpi, bounds.Height / dpi);
            _host.ScaleBasis = basis;
            _host.InvalidateMeasure();
            double pixels = InterfaceScale.For(basis.Width, basis.Height, DeviceProfile.IsLivingRoom, SettingsStore.Data.InterfaceSize) * dpi;
            int w = Math.Min(bounds.Width, (int)Math.Round(width * pixels)), h = Math.Min(bounds.Height, (int)Math.Round(height * pixels));
            var (x, y) = Services.Library.AchievementPopupLook.Place(position, bounds.X, bounds.Y, bounds.Width, bounds.Height, w, h,
                (int)Math.Round(edge * pixels), (int)Math.Round(side * pixels));
            SetWindowPos(_hwnd, TopmostWindow, x, y, w, h, NoActivateFlag);
            _source.SiteBridge.MoveAndResize(new RectInt32(0, 0, w, h));
            _source.SiteBridge.Show();
            SetWindowPos(_hwnd, TopmostWindow, 0, 0, 0, 0, ShowWindowFlag | NoActivateFlag | 0x0001 | 0x0002);
        }

        public void Hide() => ShowWindow(_hwnd, 0 /* SW_HIDE */);

        /// <summary>
        /// Leave this window out of screen copies (or put it back in): a copy of the screen then shows what is behind it.
        /// The in-game menu uses it to copy the frozen game with the menu already up.
        /// </summary>
        public bool SetCaptureHidden(bool hidden) =>
            SetWindowDisplayAffinity(_hwnd, hidden ? 0x11u /* WDA_EXCLUDEFROMCAPTURE */ : 0u /* WDA_NONE */);

        public void Dispose()
        {
            _source.Dispose();
            DestroyWindow(_hwnd);
        }

        private static IntPtr OnWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (message is 0x0021 /* WM_MOUSEACTIVATE */ or 0x024B /* WM_POINTERACTIVATE */) return new IntPtr(3);
            if (message == 0x0014 /* WM_ERASEBKGND */) return new IntPtr(1);
            if (message is 0x007E /* WM_DISPLAYCHANGE */ or 0x02E0 /* WM_DPICHANGED */)
            {
                try { DisplayChanged?.Invoke(); }
                catch (Exception ex) { DebugLogger.Log($"[Surface] display change handler failed: {ex.Message}"); }
            }
            return DefWindowProc(hwnd, message, wParam, lParam);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Style;
            public WindowProc Procedure;
            public int ClassExtra, WindowExtra;
            public IntPtr Instance, Icon, Cursor, Background;
            public string? Menu, Name;
        }

        private delegate IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClass(ref WindowClass windowClass);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    }
}
