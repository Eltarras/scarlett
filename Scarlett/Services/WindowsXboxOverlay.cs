using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// The screen Windows opens on the Xbox button (Game Bar, or the switcher on a long press), for when Scarlett acts
    /// on that button itself. In Xbox mode Windows takes the button before any app and nothing turns that off: the
    /// press reaches Scarlett only as a button in the controller's raw reports, and Windows opens its screen on the
    /// same press. So Scarlett waits for that screen and closes it, then does what the button is set to.
    /// </summary>
    internal static class WindowsXboxOverlay
    {
        // The programs Windows' screens for the button belong to.
        private static readonly string[] Owners = { "GameBar", "ShellHost", "GameBarFTServer", "XboxGameBarWidgets" };
        private const int AppearMs = 900;      // how long after the press (or the release of a hold) Windows' screen may still come
        private const int LongestWaitMs = 6000;
        private const int GoneMs = 800;        // how long closing gets before it is called still open
        private const int StepMs = 30;

        // What was shown when the button went down: Windows' screen is the one that shows after that.
        private static HashSet<IntPtr>? _atPress;
        private static long _pressAt;

        /// <summary>The Xbox button went down on a press Scarlett will act on: note what is shown now.</summary>
        public static void PressBegan()
        {
            _atPress = Shown(new Dictionary<uint, string?>());
            _pressAt = Environment.TickCount64;
        }

        /// <summary>
        /// Developer: how Windows' screen is closed, one word in LocalState\dev-xbox-close, read at each press: wing (the
        /// default), close, none, or nowait (the button's function runs at once and Windows' screen is only looked for,
        /// for trying a driver that keeps the button from Windows).
        /// </summary>
        internal static string Way()
        {
            try
            {
                var file = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "dev-xbox-close");
                if (System.IO.File.Exists(file) && System.IO.File.ReadAllText(file).Trim().ToLowerInvariant() is { Length: > 0 } named) return named;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
            return "wing";
        }

        /// <summary>
        /// Wait for Windows' screen for the Xbox button and close it. Returns once it is gone, or once it is clear none
        /// came. <paramref name="buttonDown"/> says whether the button is still held: Windows may open its screen for a
        /// long press only when its own hold time is up or on release.
        /// </summary>
        public static async Task CloseAsync(Func<bool> buttonDown)
        {
            var owners = new Dictionary<uint, string?>();
            long start = Environment.TickCount64;
            // From the moment the button went down where that is known: on a hold Windows' screen may be up already.
            var before = _atPress != null && start - _pressAt < LongestWaitMs ? _atPress : Shown(owners);
            _atPress = null;
            long deadline = start + AppearMs;
            IntPtr screen = IntPtr.Zero;
            while (true)
            {
                foreach (var window in Shown(owners))
                    if (!before.Contains(window)) { screen = window; break; }
                if (screen != IntPtr.Zero) break;
                long now = Environment.TickCount64;
                if (buttonDown() && now - start < LongestWaitMs) deadline = now + AppearMs;
                if (now >= deadline) break;
                await Task.Delay(StepMs);
            }
            if (screen == IntPtr.Zero)
            {
                DebugLogger.Log($"[XboxButton] Windows opened nothing in {Environment.TickCount64 - start} ms (in front: {Describe(GetForegroundWindow(), owners)})");
                return;
            }
            DebugLogger.Log($"[XboxButton] Windows' screen was shown after {Environment.TickCount64 - start} ms: {Describe(screen, owners)}; in front: {Describe(GetForegroundWindow(), owners)}");

            // Win + G is Game Bar's own switch. Never a key meant for the window in front, such as Escape: Game Bar
            // shows without coming to the front, so the game or Home would get it. A developer can name another way
            // in LocalState\dev-xbox-close (wing, close or none), read at each press.
            string way = Way();
            long sent = Environment.TickCount64;
            switch (way)
            {
                case "wing": Tap(0x5B /* left Windows key */, 0x47 /* G */); break;
                case "close": PostMessage(screen, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero); break;
                default:
                    DebugLogger.Log($"[XboxButton] left open ({way})");
                    return;
            }
            while (Environment.TickCount64 - sent < GoneMs)
            {
                await Task.Delay(StepMs);
                if (!(IsWindow(screen) && IsShown(screen))) break;
            }
            bool gone = !(IsWindow(screen) && IsShown(screen));
            DebugLogger.Log($"[XboxButton] {way}: {(gone ? "closed" : "still open")} after {Environment.TickCount64 - sent} ms; in front: {Describe(GetForegroundWindow(), owners)}");
        }

        /// <summary>
        /// Developer: for a few seconds after a press, every top-level window that is shown, hidden, moved or brought
        /// to the front, whatever program it belongs to. Says what Windows opens on the button and when.
        /// </summary>
        public static async Task TraceAsync(int forMs = 3500)
        {
            var owners = new Dictionary<uint, string?>();
            long start = Environment.TickCount64;
            var before = States();
            IntPtr front = GetForegroundWindow();
            int lines = 0;
            DebugLogger.Log($"[XboxButton] trace: {before.Count} top-level windows, in front: {Describe(front, owners)}");
            foreach (var (window, state) in before)
                if (state != "hidden" && Owner(window, owners) != null && lines++ < 20)
                    DebugLogger.Log($"[XboxButton] trace: already there: {Describe(window, owners)} [{state}]");
            while (Environment.TickCount64 - start < forMs && lines < 120)
            {
                await Task.Delay(StepMs);
                long at = Environment.TickCount64 - start;
                IntPtr now = GetForegroundWindow();
                if (now != front)
                {
                    front = now;
                    lines++;
                    DebugLogger.Log($"[XboxButton] trace +{at} ms: in front: {Describe(now, owners)}");
                }
                var states = States();
                foreach (var (window, state) in states)
                {
                    before.TryGetValue(window, out var was);
                    if (state == was || (was == null && state == "hidden")) continue;
                    lines++;
                    DebugLogger.Log($"[XboxButton] trace +{at} ms: {Describe(window, owners)} [{was ?? "new"} -> {state}]");
                }
                before = states;
            }
            DebugLogger.Log($"[XboxButton] trace ended after {Environment.TickCount64 - start} ms");
        }

        // Every top-level window with how it is shown: hidden, or cloaked or not, with its place and extended style.
        private static Dictionary<IntPtr, string> States()
        {
            var states = new Dictionary<IntPtr, string>();
            IntPtr window = IntPtr.Zero;
            for (int i = 0; i < 4000; i++)
            {
                window = FindWindowEx(IntPtr.Zero, window, null, null);
                if (window == IntPtr.Zero) break;
                if (!IsWindowVisible(window)) { states[window] = "hidden"; continue; }
                bool cloaked = DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out int value, sizeof(int)) == 0 && value != 0;
                GetWindowRect(window, out var r);
                states[window] = $"{(cloaked ? "cloaked" : "shown")} {r.Right - r.Left}x{r.Bottom - r.Top}@{r.Left},{r.Top} ex 0x{GetWindowLongPtr(window, -20).ToInt64() & 0xFFFFFFFF:X}";
            }
            return states;
        }

        private static void Tap(params ushort[] keys)
        {
            foreach (ushort key in keys) GameSession.SetMappedKey(key, down: true);
            for (int i = keys.Length - 1; i >= 0; i--) GameSession.SetMappedKey(keys[i], down: false);
        }

        /// <summary>
        /// Every shown top-level window that can be Windows' screen for the button: Game Bar's frame, and the windows
        /// of the programs the switcher belongs to.
        /// </summary>
        private static HashSet<IntPtr> Shown(Dictionary<uint, string?> owners)
        {
            var shown = new HashSet<IntPtr>();
            // FindWindowEx rather than EnumWindows: it also walks the windows Windows keeps above ordinary ones.
            IntPtr window = IntPtr.Zero;
            for (int i = 0; i < 4000; i++)
            {
                window = FindWindowEx(IntPtr.Zero, window, null, null);
                if (window == IntPtr.Zero) break;
                if (IsShown(window) && (IsGameBarFrame(window, owners) || Owner(window, owners) != null)) shown.Add(window);
            }
            return shown;
        }

        // Game Bar as measured on a ROG Xbox Ally X: a frame of Explorer's over the whole screen, kept above other
        // windows and never activated, cloaked while Game Bar is closed. Its widgets' own windows stay cloaked.
        private static bool IsGameBarFrame(IntPtr window, Dictionary<uint, string?> owners)
        {
            const long TopMost = 0x8, NoActivate = 0x08000000;
            long style = GetWindowLongPtr(window, -20 /* GWL_EXSTYLE */).ToInt64();
            if ((style & TopMost) == 0 || (style & NoActivate) == 0) return false;
            var cls = new StringBuilder(64);
            GetClassName(window, cls, cls.Capacity);
            if (cls.ToString() != "ApplicationFrameWindow") return false;
            GetWindowThreadProcessId(window, out uint pid);
            if (!_explorer.TryGetValue(pid, out bool explorer))
            {
                try
                {
                    using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                    explorer = string.Equals(process.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { explorer = false; }
                if (_explorer.Count > 64) _explorer.Clear();
                _explorer[pid] = explorer;
            }
            return explorer;
        }

        private static readonly Dictionary<uint, bool> _explorer = new();

        private static bool IsShown(IntPtr window)
        {
            if (!IsWindowVisible(window)) return false;
            if (DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
            return GetWindowRect(window, out var r) && r.Right - r.Left > 8 && r.Bottom - r.Top > 8;
        }

        private static string? Owner(IntPtr window, Dictionary<uint, string?> owners)
        {
            if (window == IntPtr.Zero) return null;
            GetWindowThreadProcessId(window, out uint pid);
            if (pid == 0) return null;
            if (owners.TryGetValue(pid, out var known)) return known;
            string? owner = null;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                foreach (string name in Owners)
                    if (string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase)) owner = name;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
            owners[pid] = owner;
            return owner;
        }

        private static string Describe(IntPtr window, Dictionary<uint, string?> owners)
        {
            if (window == IntPtr.Zero) return "nothing";
            GetWindowThreadProcessId(window, out uint pid);
            string program = Owner(window, owners) ?? $"pid {pid}";
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                program = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
            var cls = new StringBuilder(128);
            GetClassName(window, cls, cls.Capacity);
            var title = new StringBuilder(96);
            GetWindowText(window, title, title.Capacity);
            GetWindowRect(window, out var r);
            return $"{program} 0x{window.ToInt64():X} '{cls}' '{title}' {r.Right - r.Left}x{r.Bottom - r.Top}";
        }

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
