using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using Scarlett.Theming;

namespace Scarlett.Services
{
    /// <summary>
    /// Aim assist's outline: a thin rounded ring around the thing a click would land on, so the player sees what the
    /// pointer is on before pressing. Built like the performance overlay (OverlayService): a layered window drawn with
    /// GDI+, on a thread of its own with a Win32 message loop. The window is click-through (WS_EX_TRANSPARENT, and it
    /// answers every hit test with "transparent"), never activates or takes focus, stays out of Alt+Tab and the taskbar
    /// (a tool window without an owner button), and sits above other always-on-top windows. Being click-through also
    /// keeps it out of Scarlett's own hit testing: WindowFromPoint, which DesktopTargets uses, looks past it.
    /// <see cref="Show"/> and <see cref="Hide"/> may be called from any thread up to every output tick: they only store
    /// what is wanted and post one message to the window's thread when it changed, and several changes before that
    /// thread gets to them come out as one redraw. The window is made on the first Show; Dispose ends its thread.
    /// Every change to a window on screen makes Windows put the screen together again, and the mouse pointer waits for
    /// that, so the window is changed as little as possible: it is shown once and stays (hiding the ring draws it fully
    /// see-through rather than hiding the window), the ring appears at once rather than fading in, and a new ring is one
    /// call.
    /// </summary>
    internal sealed class DesktopAimOutline : IDisposable
    {
        /// <summary>The window is put above other always-on-top windows again at most this often, in milliseconds.</summary>
        private const long TopmostEveryMs = 5000;
        /// <summary>1080p pixels between the target's edge and the ring.</summary>
        private const float Gap = 3;
        /// <summary>The ring's width in 1080p pixels.</summary>
        private const float Line = 2;
        /// <summary>The corner radius in 1080p pixels (less for small targets).</summary>
        private static float Radius => (float)Shape.RadiusSmall;
        /// <summary>Targets larger than this many pixels either way get no outline (nothing to aim at, and a huge bitmap).</summary>
        private const int MaxSide = 4096;

        /// <summary>The light ring: white, a little translucent.</summary>
        private static readonly Color Light = GdiPalette.From(Palette.OverlayLight, Opacity.Glyph);
        /// <summary>The dark edge drawn under it, one pixel wider on each side, so the ring shows on white as well.</summary>
        private static readonly Color Dark = GdiPalette.From(Palette.Shade, Opacity.Pill);

        private const uint WM_APP_UPDATE = 0x8001, WM_APP_QUIT = 0x8002;
        private static int _classes, _errors;

        // What the callers want, under _lock.
        private readonly object _lock = new();
        private AimTarget _want;
        private double _wantScale = 1;
        private bool _wantVisible, _stopped;
        private Thread? _thread;
        /// <summary>1 while an update message is on its way to the window thread.</summary>
        private int _posted;
        private volatile IntPtr _hwnd;
        private WndProc? _proc; // kept alive for the window class

        // The window thread's own state.
        private AimTarget _shown;
        private double _shownScale;
        private bool _visible;
        private int _x, _y, _width, _height;
        private int _bitmapTargetWidth = -1, _bitmapTargetHeight = -1;
        private double _bitmapScale;
        private IntPtr _memDc, _hBitmap, _oldBitmap;
        private bool _windowShown;
        private long _topmostAt = long.MinValue / 2;
        // Timing, for the log (see TakeTiming).
        private int _updates;
        private long _longestUpdate;

        /// <summary>
        /// Outline this target (physical screen pixels) on a monitor whose pixel height divided by 1080 is scale. Nothing
        /// happens when it is already outlined; any thread.
        /// </summary>
        public void Show(AimTarget target, double scale)
        {
            if (!(scale > 0) || !double.IsFinite(scale)) scale = 1;
            lock (_lock)
            {
                if (_stopped || (_wantVisible && _want == target && _wantScale == scale)) return;
                _want = target;
                _wantScale = scale;
                _wantVisible = true;
                if (_thread == null)
                {
                    // The window thread applies what is wanted as soon as its window exists.
                    _thread = new Thread(Run) { IsBackground = true, Name = "Scarlett aim outline" };
                    _thread.SetApartmentState(ApartmentState.STA);
                    _thread.Start();
                    return;
                }
            }
            Post();
        }

        /// <summary>Hide the outline at once. Nothing happens when it is hidden already; any thread.</summary>
        public void Hide()
        {
            lock (_lock)
            {
                if (!_wantVisible) return;
                _wantVisible = false;
            }
            Post();
        }

        /// <summary>
        /// How many times the window was changed since the last call and the longest change in milliseconds, for the
        /// pointer timing line in the log. Any thread.
        /// </summary>
        public (int Updates, double LongestMs) TakeTiming()
        {
            int updates = Interlocked.Exchange(ref _updates, 0);
            long longest = Interlocked.Exchange(ref _longestUpdate, 0);
            return (updates, longest * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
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
                DebugLogger.Log("[Aim] the outline's thread didn't stop in time");
        }

        private void Post()
        {
            IntPtr hwnd = _hwnd;
            if (hwnd != IntPtr.Zero && Interlocked.Exchange(ref _posted, 1) == 0 && !PostMessage(hwnd, WM_APP_UPDATE, IntPtr.Zero, IntPtr.Zero))
                Interlocked.Exchange(ref _posted, 0);
        }

        // ------------------------------------------------------------------ window thread

        private void Run()
        {
            string className = "ScarlettAimOutline" + Interlocked.Increment(ref _classes);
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
                if (!registered) { DebugLogger.Log("[Aim] the outline's window class failed: " + Marshal.GetLastWin32Error()); return; }
                const uint WS_POPUP = 0x80000000;
                const uint EX = 0x00080000 /*LAYERED*/ | 0x00000020 /*TRANSPARENT*/ | 0x00000008 /*TOPMOST*/ | 0x00000080 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                IntPtr hwnd = CreateWindowEx(EX, className, "Scarlett aim outline", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) { DebugLogger.Log("[Aim] the outline's window failed: " + Marshal.GetLastWin32Error()); return; }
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
                DebugLogger.Log("[Aim] the outline stopped: " + ex.Message);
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
                if (Interlocked.Increment(ref _errors) <= 3) DebugLogger.Log("[Aim] the outline failed: " + ex.Message);
                return IntPtr.Zero;
            }
            return DefWindowProc(h, msg, w, l);
        }

        /// <summary>Brings the window in line with what the callers want now.</summary>
        private void Update()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!Apply()) return;
            long took = System.Diagnostics.Stopwatch.GetTimestamp() - started;
            Interlocked.Increment(ref _updates);
            if (took > Interlocked.Read(ref _longestUpdate)) Interlocked.Exchange(ref _longestUpdate, took);
        }

        /// <summary>True when the window was changed.</summary>
        private bool Apply()
        {
            AimTarget target;
            double scale;
            bool visible;
            lock (_lock)
            {
                if (_stopped) return false;
                (target, scale, visible) = (_want, _wantScale, _wantVisible);
            }
            int tw = target.Right - target.Left, th = target.Bottom - target.Top;
            if (!visible || tw <= 0 || th <= 0 || tw > MaxSide || th > MaxSide)
            {
                if (!_visible) return false;
                // Fully see-through, not hidden: showing and hiding a window costs Windows far more than this.
                Present(0);
                _visible = false;
                return true;
            }
            if (_visible && target == _shown && scale == _shownScale) return false;

            if (tw != _bitmapTargetWidth || th != _bitmapTargetHeight || scale != _bitmapScale) Render(tw, th, scale);
            if (_memDc == IntPtr.Zero) return false;
            int pad = Pad(scale);
            _x = target.Left - pad;
            _y = target.Top - pad;
            _shown = target;
            _shownScale = scale;
            Present(255);
            _visible = true;

            long now = Environment.TickCount64;
            if (!_windowShown)
            {
                ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/);
                _windowShown = true;
            }
            if (now - _topmostAt >= TopmostEveryMs)
            {
                // Other always-on-top windows may have come since: stay above them.
                _topmostAt = now;
                SetWindowPos(_hwnd, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/);
            }
            return true;
        }

        /// <summary>Pixels between the target's edge and the bitmap's: the gap, the ring, its dark edge and one for smoothing.</summary>
        private static int Pad(double scale) => (int)Math.Ceiling(Gap * scale + Math.Max(2, Line * scale) + 2);

        /// <summary>Draws the ring for a target of this size into a fresh bitmap, kept selected in a memory DC for presenting.</summary>
        private void Render(int targetWidth, int targetHeight, double scale)
        {
            FreeBitmap();
            int pad = Pad(scale);
            int width = targetWidth + 2 * pad, height = targetHeight + 2 * pad;
            float line = (float)Math.Max(2, Line * scale);
            float gap = (float)(Gap * scale);
            // The ring's centre line, in the bitmap.
            float inset = pad - gap - line / 2;
            var ring = new RectangleF(inset, inset, width - 2 * inset, height - 2 * inset);
            float radius = (float)Math.Min(Radius * scale + gap, Math.Min(ring.Width, ring.Height) / 2);

            using var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var path = Rounded(ring, radius);
                using (var dark = new Pen(Dark, line + 2)) g.DrawPath(dark, path);
                using (var light = new Pen(Light, line)) g.DrawPath(light, path);
            }

            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screen);
                _hBitmap = bmp.GetHbitmap(Color.FromArgb(0)); // tokens: local (GetHbitmap background key, not a drawn color)
                _oldBitmap = SelectObject(_memDc, _hBitmap);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
            _width = width;
            _height = height;
            _bitmapTargetWidth = targetWidth;
            _bitmapTargetHeight = targetHeight;
            _bitmapScale = scale;
        }

        private void FreeBitmap()
        {
            if (_memDc != IntPtr.Zero)
            {
                SelectObject(_memDc, _oldBitmap);
                DeleteDC(_memDc);
            }
            if (_hBitmap != IntPtr.Zero) DeleteObject(_hBitmap);
            _memDc = _hBitmap = _oldBitmap = IntPtr.Zero;
            _bitmapTargetWidth = _bitmapTargetHeight = -1;
        }

        private void Present(byte alpha)
        {
            var size = new SIZE { cx = _width, cy = _height };
            var src = new POINT();
            var dst = new POINT { x = _x, y = _y };
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
            UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
        }

        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            if (radius <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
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
        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    }
}
