using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Scarlett.Services.MouseControls;
using Scarlett.Theming;

namespace Scarlett.Services
{
    /// <summary>One line of the layout card: a key cap with the button's short name, what it does, and an optional dimmer note.</summary>
    internal sealed record DesktopCardRow(string Cap, string Text, string? Note = null);

    /// <summary>The layout card's content, built on the UI thread from the settings in use (DesktopControlsService.BuildCard).</summary>
    internal sealed record DesktopCard(string Title, IReadOnlyList<IReadOnlyList<DesktopCardRow>> Columns, IReadOnlyList<DesktopCardRow> Hints);

    /// <summary>
    /// What desktop controls put on screen: a pill at the bottom centre that says they switched on (or off in an app) and
    /// fades after a couple of seconds, and the layout card in the middle that lists what every button does. Built like
    /// the performance overlay (OverlayService): a click-through, non-activating, always-on-top layered window drawn with
    /// GDI+ on a thread of its own, so it never takes the focus from the app in front and never waits on the UI thread.
    /// One window shows one of the two at a time; the card wins. It goes on the monitor of the window in front, scaled by
    /// that monitor's DPI. Any thread may call in; drawing failures are logged and the window just stays hidden.
    /// </summary>
    internal static class DesktopControlsOverlay
    {
        private const uint WmTimer = 0x0113, WmUpdate = 0x8001;
        /// <summary>The pill shows this long at full strength, then fades over <see cref="PillFadeMs"/>.</summary>
        private const long PillShowMs = 2000, PillFadeMs = 300;
        /// <summary>For a pill with more to read.</summary>
        internal const long LongPillMs = 6000;

        private static readonly object Gate = new();
        private static Thread? _thread;
        private static IntPtr _hwnd;
        private static WndProc? _proc; // kept alive for the window class
        private static int _failures;

        // Written under Gate by any thread, read by the window's thread.
        private static (string Title, string Text, long At, long ShowMs, Place Where, IReadOnlyList<SpotHint>? Hints)? _pill;
        private static (DesktopCard Card, Place Where)? _card;
        private static int _version;

        // The window's thread only.
        private static Bitmap? _drawn;
        private static int _drawnVersion = -1;
        private static bool _shown, _timer;

        /// <summary>Where to draw: a monitor's rectangle and work area in physical pixels, and its DPI scale.</summary>
        private readonly record struct Place(int Left, int Top, int Right, int Bottom, int WorkBottom, float Scale);

        /// <summary>Show the pill: "Desktop controls" in a heavier weight, then the message.</summary>
        internal static void ShowPill(string title, string message, long showMs = PillShowMs)
        {
            lock (Gate)
            {
                _pill = (title, message, Environment.TickCount64, showMs, PlaceInFront(), null);
                _version++;
            }
            Update();
        }

        /// <summary>
        /// In the pill's place, a message about a click spot with the buttons that do something now. At the top of the screen
        /// rather than the bottom, where visual novels have their buttons.
        /// </summary>
        internal static void ShowSpotMessage(string message, IReadOnlyList<SpotHint> hints, long showMs)
        {
            lock (Gate)
            {
                _pill = ("", message, Environment.TickCount64, showMs, PlaceInFront(), hints);
                _version++;
            }
            Update();
        }

        /// <summary>Show the layout card until <see cref="HideCard"/>.</summary>
        internal static void ShowCard(DesktopCard card)
        {
            lock (Gate)
            {
                _card = (card, PlaceInFront());
                _pill = null;
                _version++;
            }
            Update();
        }

        internal static void HideCard()
        {
            lock (Gate)
            {
                if (_card == null) return;
                _card = null;
                _version++;
            }
            Update();
        }

        /// <summary>Take the pill off before its time; the card stays.</summary>
        internal static void HidePill()
        {
            lock (Gate)
            {
                if (_pill == null) return;
                _pill = null;
                _version++;
            }
            Update();
        }

        /// <summary>Take everything off the screen (desktop controls are closing).</summary>
        internal static void HideAll()
        {
            lock (Gate)
            {
                _card = null;
                _pill = null;
                _version++;
            }
            Update();
        }

        private static void Update()
        {
            EnsureThread();
            var hwnd = Interlocked.CompareExchange(ref _hwnd, IntPtr.Zero, IntPtr.Zero);
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WmUpdate, IntPtr.Zero, IntPtr.Zero);
        }

        private static void EnsureThread()
        {
            lock (Gate)
            {
                if (_thread != null) return;
                _thread = new Thread(Run) { IsBackground = true, Name = "Desktop controls overlay" };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
            }
        }

        private static void Run()
        {
            try
            {
                _proc = (h, msg, w, l) =>
                {
                    if (msg == WmUpdate || msg == WmTimer) { Draw(); return IntPtr.Zero; }
                    return DefWindowProc(h, msg, w, l);
                };
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                    hInstance = GetModuleHandle(null),
                    lpszClassName = "ScarlettDesktopControls",
                };
                RegisterClassEx(ref wc);
                const uint WS_POPUP = 0x80000000;
                const uint EX = 0x00080000 /*LAYERED*/ | 0x00000020 /*TRANSPARENT*/ | 0x00000008 /*TOPMOST*/ | 0x00000080 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                var hwnd = CreateWindowEx(EX, "ScarlettDesktopControls", "Scarlett desktop controls", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
                if (hwnd == IntPtr.Zero) { DebugLogger.Log("[Desktop] overlay window creation failed: " + Marshal.GetLastWin32Error()); return; }
                Interlocked.Exchange(ref _hwnd, hwnd);
                Draw(); // anything asked for before the window existed
                while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref m);
                    DispatchMessage(ref m);
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[Desktop] overlay stopped: " + ex.Message);
            }
        }

        /// <summary>Bring the window in line with what is asked for: the card, the pill (fading), or nothing. The window's thread.</summary>
        private static void Draw()
        {
            try
            {
                (string Title, string Text, long At, long ShowMs, Place Where, IReadOnlyList<SpotHint>? Hints)? pill;
                (DesktopCard Card, Place Where)? card;
                int version;
                lock (Gate) { pill = _pill; card = _card; version = _version; }

                if (card is { } c)
                {
                    Timer(false);
                    if (version != _drawnVersion || !_shown)
                    {
                        Replace(RenderCard(c.Card, c.Where.Scale, c.Where.Right - c.Where.Left), version);
                        Present(c.Where.Left + (c.Where.Right - c.Where.Left - _drawn!.Width) / 2,
                            c.Where.Top + (c.Where.Bottom - c.Where.Top - _drawn.Height) / 2, 255);
                    }
                    return;
                }
                if (pill is { } p)
                {
                    long age = Environment.TickCount64 - p.At;
                    if (age >= p.ShowMs + PillFadeMs)
                    {
                        lock (Gate) if (_version == version) _pill = null;
                        Hide();
                        return;
                    }
                    Timer(true);
                    if (version != _drawnVersion)
                        Replace(p.Hints == null ? RenderPill(p.Title, p.Text, p.Where.Scale)
                            : SpotMessageDrawing.Render(p.Text, p.Hints, p.Where.Scale, (p.Where.Right - p.Where.Left) * 0.92f, TypeRamp.GdiFamily,
                                new SpotMessageColors(Back, GdiPalette.From(Palette.Text), Dim, Accent, GdiPalette.From(Palette.TextOnAccent))), version);
                    byte alpha = age <= p.ShowMs ? (byte)255 : (byte)Math.Clamp(255 * (1 - (age - p.ShowMs) / (double)PillFadeMs), 0, 255);
                    int margin = (int)(56 * p.Where.Scale);
                    Present(p.Where.Left + (p.Where.Right - p.Where.Left - _drawn!.Width) / 2, p.Hints != null ? p.Where.Top + margin : p.Where.WorkBottom - _drawn.Height - margin, alpha);
                    return;
                }
                Hide();
            }
            catch (Exception ex)
            {
                if (++_failures <= 3) DebugLogger.Log("[Desktop] overlay draw failed: " + ex.Message);
                Hide();
            }
        }

        private static void Replace(Bitmap bitmap, int version)
        {
            _drawn?.Dispose();
            _drawn = bitmap;
            _drawnVersion = version;
        }

        private static void Hide()
        {
            Timer(false);
            if (_shown) { ShowWindow(_hwnd, 0 /*SW_HIDE*/); _shown = false; }
            _drawn?.Dispose();
            _drawn = null;
            _drawnVersion = -1;
        }

        /// <summary>The fade timer runs only while the pill is up.</summary>
        private static void Timer(bool on)
        {
            if (on == _timer) return;
            _timer = on;
            if (on) SetTimer(_hwnd, (IntPtr)1, 33, IntPtr.Zero);
            else KillTimer(_hwnd, (IntPtr)1);
        }

        // ── Where ───────────────────────────────────────────────────────

        /// <summary>The monitor of the window in front (the primary monitor's when there is none), with its DPI.</summary>
        private static Place PlaceInFront()
        {
            try
            {
                var monitor = MonitorFromWindow(GetForegroundWindow(), 2 /*MONITOR_DEFAULTTONEAREST*/);
                if (monitor == IntPtr.Zero) monitor = MonitorFromWindow(IntPtr.Zero, 1 /*MONITOR_DEFAULTTOPRIMARY*/);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    float scale = GetDpiForMonitor(monitor, 0 /*MDT_EFFECTIVE_DPI*/, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96f : GetDpiForSystem() / 96f;
                    return new Place(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom, info.rcWork.Bottom, scale);
                }
            }
            catch (Exception ex)
            {
                if (++_failures <= 3) DebugLogger.Log("[Desktop] overlay can't find the monitor: " + ex.Message);
            }
            float system = GetDpiForSystem() / 96f;
            return new Place(0, 0, (int)(1280 * system), (int)(800 * system), (int)(800 * system), system);
        }

        // ── Drawing ─────────────────────────────────────────────────────

        // The performance overlay's look: dark translucent rounded shapes, light text.
        private static readonly Color Back = GdiPalette.From(Palette.Background, 215), CapLine = GdiPalette.From(Palette.OverlayLight, Opacity.Text),
            Dim = GdiPalette.From(Palette.OverlayLight, Opacity.Text);
        // Read when the pill is drawn, so it's in the accent chosen now (this runs on the overlay's own thread).
        private static Color Accent => GdiPalette.From(Palette.Accent);

        private static Bitmap RenderPill(string title, string message, float scale)
        {
            using var bold = new Font(TypeRamp.GdiFamily, 14f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var regular = new Font(TypeRamp.GdiFamily, 14f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var probe = new Bitmap(1, 1);
            using var pg = Graphics.FromImage(probe);
            SizeF Measure(string s, Font f) => pg.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic);

            float pad = 18 * scale, height = 40 * scale, glyph = 12 * scale, gap = 10 * scale;
            var titleSize = Measure(title, bold);
            var textSize = Measure(message, regular);
            float width = pad + glyph + gap + titleSize.Width + gap + textSize.Width + pad;
            var bmp = new Bitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var bg = new SolidBrush(Back))
            using (var path = Rounded(new RectangleF(0, 0, bmp.Width, bmp.Height), (float)Shape.Pill(bmp.Height)))
                g.FillPath(bg, path);
            // A small mouse: a rounded outline with the wheel line, in the accent colour.
            float mx = pad, my = (height - glyph * 1.35f) / 2;
            using (var pen = new Pen(Accent, 1.6f * scale))
            using (var mouse = Rounded(new RectangleF(mx, my, glyph, glyph * 1.35f), glyph / 2))
            {
                g.DrawPath(pen, mouse);
                g.DrawLine(pen, mx + glyph / 2, my + glyph * 0.25f, mx + glyph / 2, my + glyph * 0.55f);
            }
            float x = pad + glyph + gap;
            Text(g, title, bold, GdiPalette.From(Palette.Text), x, (height - titleSize.Height) / 2);
            Text(g, message, regular, Dim, x + titleSize.Width + gap, (height - textSize.Height) / 2);
            return bmp;
        }

        /// <summary>The card, made smaller when it would be wider than most of the monitor (long translations, a small screen).</summary>
        private static Bitmap RenderCard(DesktopCard card, float scale, int monitorWidth)
        {
            var bmp = RenderCardAt(card, scale);
            float room = monitorWidth * 0.92f;
            if (bmp.Width <= room) return bmp;
            float smaller = scale * room / bmp.Width;
            bmp.Dispose();
            return RenderCardAt(card, smaller);
        }

        private static Bitmap RenderCardAt(DesktopCard card, float scale)
        {
            using var title = new Font(TypeRamp.GdiFamily, 18f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var text = new Font(TypeRamp.GdiFamily, 13.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var note = new Font(TypeRamp.GdiFamily, 12f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            using var cap = new Font(TypeRamp.GdiFamily, 11f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var probe = new Bitmap(1, 1);
            using var pg = Graphics.FromImage(probe);
            SizeF Measure(string s, Font f) => pg.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic);

            float pad = 24 * scale, row = 32 * scale, capHeight = 22 * scale, capPad = 7 * scale, capGap = 10 * scale;
            float columnGap = 32 * scale, titleGap = 14 * scale, footerGap = 18 * scale;
            float CapWidth(string s) => Math.Max(capHeight * 1.4f, Measure(s, cap).Width + capPad * 2);
            float RowWidth(DesktopCardRow r) => Measure(r.Text, text).Width + (r.Note != null ? Measure(" · " + r.Note, note).Width : 0);

            var columns = card.Columns.Select(rows => (Rows: rows,
                Caps: rows.Count == 0 ? 0 : rows.Max(r => CapWidth(r.Cap)),
                Texts: rows.Count == 0 ? 0 : rows.Max(RowWidth))).ToList();
            float body = columns.Sum(c => c.Caps + capGap + c.Texts) + columnGap * Math.Max(0, columns.Count - 1);
            float hintsWidth = card.Hints.Sum(h => CapWidth(h.Cap) + capGap + Measure(h.Text, text).Width) + columnGap * Math.Max(0, card.Hints.Count - 1);
            var titleSize = Measure(card.Title, title);
            float width = pad * 2 + Math.Max(body, Math.Max(hintsWidth, titleSize.Width));
            int rows = columns.Count == 0 ? 0 : columns.Max(c => c.Rows.Count);
            float bodyTop = pad + titleSize.Height + titleGap;
            float footerTop = bodyTop + rows * row + footerGap;
            float height = footerTop + row + pad * 0.6f;

            var bmp = new Bitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var bg = new SolidBrush(Back))
            using (var path = Rounded(new RectangleF(0, 0, bmp.Width, bmp.Height), (float)Shape.RadiusXXL * scale))
                g.FillPath(bg, path);

            Text(g, card.Title, title, GdiPalette.From(Palette.Text), pad, pad);

            void Cap(string s, float x, float y, float w)
            {
                using var pen = new Pen(CapLine, 1.5f * scale);
                using var outline = Rounded(new RectangleF(x, y + (row - capHeight) / 2, w, capHeight), (float)Shape.RadiusSmall * scale);
                g.DrawPath(pen, outline);
                var size = Measure(s, cap);
                Text(g, s, cap, GdiPalette.From(Palette.Text), x + (w - size.Width) / 2, y + (row - size.Height) / 2);
            }

            float cx = pad + Math.Max(0, (width - pad * 2 - body) / 2);
            foreach (var column in columns)
            {
                float y = bodyTop;
                foreach (var r in column.Rows)
                {
                    Cap(r.Cap, cx, y, column.Caps);
                    float tx = cx + column.Caps + capGap;
                    var size = Measure(r.Text, text);
                    Text(g, r.Text, text, GdiPalette.From(Palette.Text), tx, y + (row - size.Height) / 2);
                    if (r.Note != null)
                    {
                        var noteSize = Measure(" · " + r.Note, note);
                        Text(g, " · " + r.Note, note, Dim, tx + size.Width, y + (row - noteSize.Height) / 2);
                    }
                    y += row;
                }
                cx += column.Caps + capGap + column.Texts + columnGap;
            }

            using (var line = new Pen(GdiPalette.From(Palette.OverlayLight, Opacity.Fill), 1f * scale))
                g.DrawLine(line, pad, footerTop - footerGap / 2, width - pad, footerTop - footerGap / 2);
            float hx = width - pad - hintsWidth;
            foreach (var h in card.Hints)
            {
                float w = CapWidth(h.Cap);
                Cap(h.Cap, hx, footerTop, w);
                var size = Measure(h.Text, text);
                Text(g, h.Text, text, Dim, hx + w + capGap, footerTop + (row - size.Height) / 2);
                hx += w + capGap + size.Width + columnGap;
            }
            return bmp;
        }

        private static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using var b = new SolidBrush(c);
            g.DrawString(s, f, b, x, y, StringFormat.GenericTypographic);
        }

        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ── Put the bitmap on screen ────────────────────────────────────

        private static void Present(int x, int y, byte alpha)
        {
            var bmp = _drawn;
            if (bmp == null) return;
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
            IntPtr hbmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hbmp); // tokens: local (GetHbitmap background key, not a drawn color)
            try
            {
                var size = new SIZE { cx = bmp.Width, cy = bmp.Height };
                var src = new POINT();
                var dst = new POINT { x = x, y = y };
                var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 /*AC_SRC_ALPHA*/ };
                UpdateLayeredWindow(_hwnd, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            }
            finally
            {
                SelectObject(mem, old);
                DeleteObject(hbmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
            if (!_shown) { ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/); _shown = true; }
            // Full-screen apps can be topmost too; stay above them.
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
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr h, IntPtr id);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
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
