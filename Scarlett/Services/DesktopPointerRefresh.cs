using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Keeps the screen being drawn where the pointer is while the controller moves it. With an app covering the whole
    /// screen (a browser in Xbox mode), Windows hands the screen to that app and the display is only updated when the
    /// app draws: over a still page the arrow stayed where it was while the pointer itself moved on, and jumped when
    /// something under it changed (seen on the ROG Xbox Ally X with Edge). A small window that follows the pointer and
    /// is drawn again at every movement makes Windows put the screen together itself, and marks the area around the
    /// pointer as changed. It is as good as invisible (black at 1/255 opacity), click-through (WS_EX_TRANSPARENT, and it
    /// answers every hit test with "transparent"), never takes focus, and stays out of Alt+Tab and the taskbar.
    /// Built like DesktopAimOutline: a layered window on a thread of its own. <see cref="Moved"/> may be called from any
    /// thread at every tick: it stores the position and posts one message when none is on its way. Exists only while
    /// desktop controls are on; Dispose ends its thread.
    /// </summary>
    internal sealed class DesktopPointerRefresh : IDisposable
    {
        /// <summary>The window's side in 1080p pixels: the arrow and a margin around it.</summary>
        private const double Side = 96;
        /// <summary>How far left of and above the pointer's tip the window starts, in 1080p pixels.</summary>
        private const double Lead = 24;
        /// <summary>The window is put above other always-on-top windows again at most this often, in milliseconds.</summary>
        private const long TopmostEveryMs = 5000;

        private const uint WM_APP_UPDATE = 0x8001, WM_APP_QUIT = 0x8002;
        private static int _classes, _errors;

        private readonly object _lock = new();
        private int _wantX, _wantY;
        private double _wantScale = 1;
        private bool _stopped;
        private Thread? _thread;
        private int _posted;
        private volatile IntPtr _hwnd;
        private WndProc? _proc; // kept alive for the window class

        // The window thread's own state.
        private int _side;
        private IntPtr _memDc, _hBitmap, _oldBitmap;
        private bool _windowShown, _flip;
        private long _topmostAt = long.MinValue / 2;

        /// <summary>
        /// The pointer was moved to (x, y), physical screen pixels, on a monitor whose pixel height divided by 1080 is
        /// scale. Any thread, every tick the pointer moves.
        /// </summary>
        public void Moved(int x, int y, double scale)
        {
            if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
            lock (_lock)
            {
                if (_stopped) return;
                _wantX = x;
                _wantY = y;
                _wantScale = scale;
                if (_thread == null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Scarlett pointer refresh" };
                    _thread.SetApartmentState(ApartmentState.STA);
                    _thread.Start();
                    return;
                }
            }
            IntPtr hwnd = _hwnd;
            if (hwnd != IntPtr.Zero && Interlocked.Exchange(ref _posted, 1) == 0 && !PostMessage(hwnd, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero))
                Interlocked.Exchange(ref _posted, 0);
        }

        /// <summary>Remove the window and end its thread. Any thread but the window's.</summary>
        public void Dispose()
        {
            Thread? thread;
            lock (_lock)
            {
                if (_stopped) return;
                _stopped = true;
                thread = _thread;
            }
            IntPtr hwnd = _hwnd;
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
            if (thread != null && thread != Thread.CurrentThread && !thread.Join(500))
                DebugLogger.Log("[Desktop] the pointer refresh thread didn't stop in time");
        }

        /// <summary>
        /// What Windows says about the mouse pointer: 1 showing, 0 hidden, 2 hidden after a touch, -1 when it can't
        /// say. For the pointer timing line in the log.
        /// </summary>
        internal static int CursorState()
        {
            var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            return GetCursorInfo(ref info) ? (int)info.flags : -1;
        }

        // ------------------------------------------------------------------ window thread

        private void Run()
        {
            string className = "ScarlettPointerRefresh" + Interlocked.Increment(ref _classes);
            IntPtr instance = GetModuleHandle(null);
            bool registered = false;
            try
            {
                _proc = WindowProc;
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                    hInstance = instance,
                    lpszClassName = className,
                };
                registered = RegisterClassEx(ref wc) != 0;
                if (!registered) { DebugLogger.Log("[Desktop] the pointer refresh window class failed: " + Marshal.GetLastWin32Error()); return; }
                const uint WS_POPUP = 0x80000000;
                const uint EX = 0x00080000 /*LAYERED*/ | 0x00000020 /*TRANSPARENT*/ | 0x00000008 /*TOPMOST*/ | 0x00000080 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                IntPtr hwnd = CreateWindowEx(EX, className, "Scarlett pointer refresh", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) { DebugLogger.Log("[Desktop] the pointer refresh window failed: " + Marshal.GetLastWin32Error()); return; }
                _hwnd = hwnd;
                bool stopped;
                lock (_lock) stopped = _stopped;
                if (stopped) DestroyWindow(hwnd);
                else Update();
                while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[Desktop] the pointer refresh stopped: " + ex.Message);
            }
            finally
            {
                _hwnd = IntPtr.Zero;
                FreeBitmap();
                if (registered) UnregisterClass(className, instance);
            }
        }

        private IntPtr WindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l)
        {
            try
            {
                switch (msg)
                {
                    case WM_APP_UPDATE:
                        Interlocked.Exchange(ref _posted, 0);
                        Update();
                        return IntPtr.Zero;
                    case 0x0084 /*WM_NCHITTEST*/:
                        return new IntPtr(-1) /*HTTRANSPARENT*/;
                    case 0x0021 /*WM_MOUSEACTIVATE*/:
                        return new IntPtr(3) /*MA_NOACTIVATE*/;
                    case WM_APP_QUIT:
                        DestroyWindow(h);
                        return IntPtr.Zero;
                    case 0x0002 /*WM_DESTROY*/:
                        PostQuitMessage(0);
                        return IntPtr.Zero;
                }
            }
            catch (Exception ex)
            {
                // An exception must not cross the native window procedure.
                if (Interlocked.Increment(ref _errors) <= 3) DebugLogger.Log("[Desktop] the pointer refresh failed: " + ex.Message);
                return IntPtr.Zero;
            }
            return DefWindowProc(h, msg, w, l);
        }

        /// <summary>Move the window to the pointer and draw it again.</summary>
        private void Update()
        {
            int x, y;
            double scale;
            lock (_lock)
            {
                if (_stopped) return;
                (x, y, scale) = (_wantX, _wantY, _wantScale);
            }
            int side = Math.Clamp((int)Math.Round(Side * scale), 32, 512);
            if (side != _side) Render(side);
            if (_memDc == IntPtr.Zero) return;

            int lead = (int)Math.Round(Lead * scale);
            var size = new SIZE { cx = _side, cy = _side };
            var src = new POINT();
            var dst = new POINT { x = x - lead, y = y - lead };
            // The opacity alternates so that every call is a change, even with the pointer on the same pixel.
            _flip = !_flip;
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = _flip ? (byte)255 : (byte)254, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
            UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);

            long now = Environment.TickCount64;
            if (!_windowShown)
            {
                ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/);
                _windowShown = true;
            }
            if (now - _topmostAt >= TopmostEveryMs)
            {
                _topmostAt = now;
                SetWindowPos(_hwnd, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
            }
        }

        /// <summary>A square of black at 1/255 opacity (premultiplied), kept selected in a memory DC for presenting.</summary>
        private void Render(int side)
        {
            FreeBitmap();
            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = side, biHeight = -side, biPlanes = 1, biBitCount = 32,
            };
            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screen);
                _hBitmap = CreateDIBSection(_memDc, ref header, 0 /*DIB_RGB_COLORS*/, out IntPtr bits, IntPtr.Zero, 0);
                if (_hBitmap == IntPtr.Zero || bits == IntPtr.Zero)
                {
                    DeleteDC(_memDc);
                    _memDc = IntPtr.Zero;
                    return;
                }
                int[] row = new int[side];
                Array.Fill(row, 0x01000000);
                for (int y = 0; y < side; y++) Marshal.Copy(row, 0, bits + y * side * 4, side);
                _oldBitmap = SelectObject(_memDc, _hBitmap);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
            _side = side;
        }

        private void FreeBitmap()
        {
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBitmap != IntPtr.Zero) SelectObject(_memDc, _oldBitmap);
                DeleteDC(_memDc);
            }
            if (_hBitmap != IntPtr.Zero) DeleteObject(_hBitmap);
            _memDc = _hBitmap = _oldBitmap = IntPtr.Zero;
            _side = 0;
        }

        // ------------------------------------------------------------------ Win32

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
        [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO { public int cbSize; public uint flags; public IntPtr hCursor; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool UnregisterClass(string cls, IntPtr instance);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    }
}
