using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Scarlett.Services.MouseControls;
using Scarlett.Theming;

namespace Scarlett.Services
{
    /// <summary>
    /// The saved click spots over the game while one is being set or removed (DesktopControlsService): a badge with each
    /// button beside its spot. A window like DesktopControlsOverlay's, over the game's own: click-through, never active,
    /// always on top, on a thread of its own. Any thread may call in; when drawing fails nothing shows and setting goes on.
    /// </summary>
    internal static class DesktopSpotMarkers
    {
        private const uint WmUpdate = 0x8001;

        private static readonly object Gate = new();
        private static Thread? _thread;
        private static IntPtr _hwnd;
        private static WndProc? _proc; // kept alive for the window class
        private static int _failures;
        private static (IReadOnlyList<SpotMark> Marks, AimArea Area, IntPtr Game, bool Removing)? _wanted;

        /// <summary>Show these spots over the game's window until <see cref="Hide"/>; in red while one is to be removed.</summary>
        public static void Show(IReadOnlyList<SpotMark> marks, AimArea area, IntPtr game, bool removing)
        {
            lock (Gate)
            {
                _wanted = marks.Count == 0 ? null : (marks, area, game, removing);
                if (_wanted != null && _thread == null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Click spots overlay" };
                    _thread.SetApartmentState(ApartmentState.STA);
                    _thread.Start();
                }
            }
            Update();
        }

        public static void Hide()
        {
            lock (Gate) _wanted = null;
            Update();
        }

        private static void Update()
        {
            var hwnd = Interlocked.CompareExchange(ref _hwnd, IntPtr.Zero, IntPtr.Zero);
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WmUpdate, IntPtr.Zero, IntPtr.Zero);
        }

        private static void Run()
        {
            try
            {
                _proc = (h, msg, w, l) =>
                {
                    if (msg == WmUpdate) { Draw(); return IntPtr.Zero; }
                    return DefWindowProc(h, msg, w, l);
                };
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                    hInstance = GetModuleHandle(null),
                    lpszClassName = "ScarlettClickSpots",
                };
                RegisterClassEx(ref wc);
                const uint WS_POPUP = 0x80000000;
                const uint EX = 0x00080000 /*LAYERED*/ | 0x00000020 /*TRANSPARENT*/ | 0x00000008 /*TOPMOST*/ | 0x00000080 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                var hwnd = CreateWindowEx(EX, "ScarlettClickSpots", "Scarlett click spots", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) { DebugLogger.Log("[Desktop] click spots window creation failed: " + Marshal.GetLastWin32Error()); return; }
                Interlocked.Exchange(ref _hwnd, hwnd);
                Draw(); // asked for before the window existed
                while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[Desktop] click spots overlay stopped: " + ex.Message);
            }
        }

        /// <summary>The window's thread.</summary>
        private static void Draw()
        {
            try
            {
                (IReadOnlyList<SpotMark> Marks, AimArea Area, IntPtr Game, bool Removing)? wanted;
                lock (Gate) wanted = _wanted;
                if (wanted is not { } w) { ShowWindow(_hwnd, 0 /*SW_HIDE*/); return; }
                var monitor = MonitorFromWindow(w.Game, 2 /*MONITOR_DEFAULTTONEAREST*/);
                float scale = GetDpiForMonitor(monitor, 0 /*MDT_EFFECTIVE_DPI*/, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1;
                var colors = new SpotColors(
                    Badge: GdiPalette.From(w.Removing ? Palette.Danger : Palette.Background, 255),
                    Line: GdiPalette.From(w.Removing ? Palette.DangerText : Palette.Accent),
                    Text: GdiPalette.From(Palette.Text),
                    Edge: GdiPalette.From(Palette.Background, 215));
                using var bmp = SpotMarkersDrawing.Render(w.Marks, (int)w.Area.Width, (int)w.Area.Height, scale, TypeRamp.GdiFamily, colors);
                Present(bmp, (int)w.Area.Left, (int)w.Area.Top);
            }
            catch (Exception ex)
            {
                if (++_failures <= 3) DebugLogger.Log("[Desktop] click spots can't be drawn: " + ex.Message);
                ShowWindow(_hwnd, 0 /*SW_HIDE*/);
            }
        }

        private static void Present(Bitmap bmp, int x, int y)
        {
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hbmp); // tokens: local (GetHbitmap background key, not a drawn color)
            try
            {
                var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
                var src = new POINT();
                var dst = new POINT { x = x, y = y };
                var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
                UpdateLayeredWindow(_hwnd, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            }
            finally
            {
                SelectObject(mem, old);
                DeleteObject(hbmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
            ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/);
            // Full-screen games can be topmost too; stay above them.
            SetWindowPos(_hwnd, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
        }

        // ── Win32 ───────────────────────────────────────────────────────

        private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize, style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string? lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    }
}
