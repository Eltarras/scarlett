using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Drives the player's own copy of Lossless Scaling (a separate app, sold on Steam): finds it, starts it, and asks it to
    /// scale the game in front by pressing its Scale shortcut, which is how the app itself expects to be used. For frame
    /// generation it changes the frame generation part of its settings file while it is closed, then starts it again.
    /// Scarlett doesn't include it or know whether it is scaling: it records what it did. Everything fails soft.
    /// The rules (paths, the shortcut, when to act, the settings file) are in <see cref="LosslessScalingRules"/>.
    /// </summary>
    internal static class LosslessScaling
    {
        // ── Finding it ──────────────────────────────────────────────────

        private static volatile string? _exePath;
        private static int _looking;
        private static DateTime _lookedAt = DateTime.MinValue;

        /// <summary>Where LosslessScaling.exe is, or null when it wasn't found (or hasn't been looked for yet).</summary>
        public static string? ExePath => _exePath;
        public static bool Installed => _exePath != null;

        /// <summary>LosslessScaling.exe's file version, read with <see cref="ExePath"/>; null when it can't be read.</summary>
        private static volatile Version? _exeVersion;

        /// <summary>Look for it again off the UI thread, at most every 30 seconds unless forced.</summary>
        public static void Refresh(bool force = false)
        {
            if (!force && DateTime.UtcNow - _lookedAt < TimeSpan.FromSeconds(30)) return;
            if (Interlocked.Exchange(ref _looking, 1) == 1) return;
            _lookedAt = DateTime.UtcNow;
            _ = Task.Run(() =>
            {
                try
                {
                    var found = Find();
                    // A version that can't be read this once (Steam is updating it) stays as it was last read.
                    var version = FileVersion(found) ?? (found == null || found == _exePath ? _exeVersion : null);
                    if (found != _exePath || version != _exeVersion) DebugLogger.Log(found != null ? $"[Lossless] found {found} ({version?.ToString() ?? "version unknown"})" : "[Lossless] not installed");
                    _exeVersion = version;
                    _exePath = found;
                }
                catch (Exception ex) { DebugLogger.Log($"[Lossless] looking for it failed: {ex.Message}"); }
                finally { Interlocked.Exchange(ref _looking, 0); }
            });
        }

        /// <summary>In a Steam library (its app manifest's folder first), else where a running copy was started from.</summary>
        private static string? Find()
        {
            var libraries = new List<(string, string?)>();
            foreach (var apps in GameSources.SteamAppsFolders())
            {
                string? dir = null;
                try
                {
                    var manifest = Path.Combine(apps, $"appmanifest_{LosslessScalingRules.SteamAppId}.acf");
                    if (File.Exists(manifest)) dir = VdfNode.Parse(File.ReadAllText(manifest)).Child("AppState")?.Get("installdir");
                }
                catch (Exception ex) { DebugLogger.Log($"[Lossless] reading its Steam manifest failed: {ex.Message}"); }
                libraries.Add((apps, dir));
            }
            var exe = LosslessScalingRules.ExeCandidates(libraries).FirstOrDefault(File.Exists);
            if (exe != null) return exe;
            return RunningProcess(out var path) != 0 && path != null && File.Exists(path) ? path : null;
        }

        private static Version? FileVersion(string? exe)
        {
            if (exe == null) return null;
            try
            {
                var v = FileVersionInfo.GetVersionInfo(exe);
                return v.FileMajorPart > 0 ? new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart) : null;
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] reading its version failed: {ex.Message}"); return null; }
        }

        // ── Its process ─────────────────────────────────────────────────

        /// <summary>The id of a running Lossless Scaling (0: not running), and where its program is when that can be read.</summary>
        private static int RunningProcess(out string? path)
        {
            path = null;
            var found = Process.GetProcessesByName(LosslessScalingRules.ProcessName);
            try
            {
                if (found.Length == 0) return 0;
                path = ProcessPath(found[0].Id);
                return found[0].Id;
            }
            finally { foreach (var p in found) p.Dispose(); }
        }

        private static (int Pid, DateTime At) _runningCache;

        /// <summary>The id of the running Lossless Scaling, or 0; looked up at most once a second (the menu asks every second).</summary>
        public static int RunningPid
        {
            get
            {
                var cached = _runningCache;
                if (DateTime.UtcNow - cached.At < TimeSpan.FromSeconds(1)) return cached.Pid;
                int pid = RunningProcess(out _);
                _runningCache = (pid, DateTime.UtcNow);
                return pid;
            }
        }

        public static bool Running => RunningPid != 0;

        // ── Its settings ────────────────────────────────────────────────

        /// <summary>
        /// %LOCALAPPDATA%\Lossless Scaling\Settings.xml. A packaged app sees the real folder here; Windows would keep new
        /// files Scarlett creates in it (the backup) in Scarlett's private copy, so Package.appxmanifest excludes this
        /// folder from that, and the settings file itself is changed in place (changes to an existing file under AppData
        /// always go to the real file).
        /// </summary>
        private static string SettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lossless Scaling", "Settings.xml");

        private static volatile SettingsSeen? _settings;
        private sealed record SettingsSeen(DateTime Written, LosslessShortcut Shortcut, bool Admin, bool Editable, string? Text = null);

        /// <summary>The Scale shortcut from Lossless Scaling's settings (its default when they can't be read). Read again when the file changes.</summary>
        public static LosslessShortcut Shortcut => ReadSettings().Shortcut;

        /// <summary>Its settings file is there and reads as one Scarlett can change frame generation in.</summary>
        public static bool SettingsEditable => ReadSettings().Editable;

        /// <summary>It has no settings file yet: it has never been opened and closed on this device.</summary>
        public static bool NeverOpened => !File.Exists(SettingsPath);

        private static SettingsSeen ReadSettings()
        {
            try
            {
                var path = SettingsPath;
                if (!File.Exists(path)) return new(default, new LosslessShortcut(LosslessScalingRules.DefaultCombo, LosslessShortcutSource.Default), false, false);
                var written = File.GetLastWriteTimeUtc(path);
                if (_settings is { } s && s.Written == written) return s;
                string text = Decode(ReadShared(path)).Text;
                var shortcut = LosslessScalingRules.ShortcutFrom(text);
                bool admin = LosslessScalingRules.StartsAsAdmin(text);
                bool editable = LosslessScalingRules.CanEditFrameGeneration(text);
                var seen = new SettingsSeen(written, shortcut, admin, editable, text);
                _settings = seen;
                KeepLsfgNews(text);
                DebugLogger.Log($"[Lossless] shortcut {shortcut.Source}: {shortcut.Raw ?? "Ctrl+Alt+S"}{(admin ? "; starts as admin" : "")}{(editable ? "" : "; frame generation can't be set in its settings")}");
                return seen;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] reading its settings failed: {ex.Message}");
                return new(default, new LosslessShortcut(LosslessScalingRules.DefaultCombo, LosslessShortcutSource.Default), false, false);
            }
        }

        /// <summary>A file's bytes, shared with Lossless Scaling, which may be writing it right now.</summary>
        private static byte[] ReadShared(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        /// <summary>The text of the settings file, and the byte order mark it starts with (kept when Scarlett writes it back).</summary>
        private static (string Text, byte[] Bom, Encoding Encoding) Decode(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return (new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3), new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false));
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return (new UnicodeEncoding(false, false).GetString(bytes, 2, bytes.Length - 2), new byte[] { 0xFF, 0xFE }, new UnicodeEncoding(false, false));
            return (new UTF8Encoding(false).GetString(bytes), Array.Empty<byte>(), new UTF8Encoding(false));
        }

        // ── What Scarlett did, per game session ─────────────────────────

        private sealed class Session
        {
            public int Presses;
            /// <summary>The Lossless Scaling process the presses went to: a new one starts out not scaling.</summary>
            public int LosslessPid;
            public LosslessOutcome Last;
        }

        private static readonly object Gate = new();
        private static readonly Dictionary<string, Session> Sessions = new();
        private static int _busy;

        /// <summary>What Scarlett last did for this game's session, and whether its latest press asked to scale (false: to stop).</summary>
        public static (LosslessOutcome Outcome, bool AskedToScale) LastFor(Game game, IntPtr window)
        {
            int pid = WindowProcess(window);
            if (pid == 0) return (LosslessOutcome.None, false);
            int running = RunningPid;
            lock (Gate)
            {
                if (!Sessions.TryGetValue(LosslessScalingRules.SessionKey(game.Key, pid), out var s)) return (LosslessOutcome.None, false);
                // Lossless Scaling closed or restarted since: whatever was asked no longer holds.
                if (s.Last is LosslessOutcome.Asked or LosslessOutcome.AlreadyScaling && s.LosslessPid != running) return (LosslessOutcome.None, false);
                return (s.Last, LosslessScalingRules.AskedToScale(s.Presses));
            }
        }

        /// <summary>Scarlett already acted for this session (so it doesn't press again by itself).</summary>
        private static bool Handled(string session)
        {
            lock (Gate) return Sessions.ContainsKey(session);
        }

        /// <param name="scalingBefore">Known before the press: scaling was on (true) or off (false); null: only as Scarlett's own presses say.</param>
        private static void Record(string session, LosslessOutcome outcome, int losslessPid = 0, bool pressed = false, bool? scalingBefore = null)
        {
            lock (Gate)
            {
                if (!Sessions.TryGetValue(session, out var s)) Sessions[session] = s = new Session();
                if (pressed)
                {
                    if (s.LosslessPid != losslessPid) s.Presses = 0;
                    if (scalingBefore is bool on) s.Presses = on ? 1 : 0;
                    s.LosslessPid = losslessPid;
                    s.Presses++;
                }
                else if (outcome == LosslessOutcome.AlreadyScaling)
                {
                    s.LosslessPid = losslessPid;
                    s.Presses = 1; // on, as after one press: the next one stops it
                }
                s.Last = outcome;
            }
        }

        // ── Asking it to scale ──────────────────────────────────────────

        /// <summary>
        /// Start Lossless Scaling if it isn't running, put the game back in front and press the Scale shortcut once (which
        /// switches scaling on or off). <paramref name="auto"/>: Scarlett is doing it by itself as the game starts. Then, and
        /// when Lossless Scaling had to be started, scaling is to go on: nothing is pressed where it is on already or its own
        /// Auto Scale sees to it (<see cref="PressForAsync"/>). Never throws.
        /// </summary>
        public static void Ask(Game game, IntPtr window, bool auto, TimeSpan delay) =>
            _ = Task.Run(() => PressAsync(game, window, auto, delay)); // off the UI thread: it waits, presses keys and looks at processes

        private static async Task<LosslessOutcome> PressAsync(Game game, IntPtr window, bool auto, TimeSpan delay)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1)
            {
                DebugLogger.Log($"[Lossless] still busy with the last request; {game.Name} skipped");
                return LosslessOutcome.None;
            }
            string tag = auto ? "auto" : "menu";
            string? session = null;
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay);
                if (!IsAlive(window)) window = GameSession.MainWindow(game);
                int gamePid = WindowProcess(window);
                if (gamePid == 0) { DebugLogger.Log($"[Lossless] {tag}: {game.Name} has no window"); return LosslessOutcome.NotInFront; }
                session = LosslessScalingRules.SessionKey(game.Key, gamePid);

                var shortcut = Shortcut;
                if (shortcut.Combo == 0)
                {
                    DebugLogger.Log($"[Lossless] {tag}: can't press its shortcut ({shortcut.Raw})");
                    Record(session, LosslessOutcome.NoShortcut);
                    return LosslessOutcome.NoShortcut;
                }

                if (auto) await PutSharedBackAsync(window);
                int losslessPid = RunningProcess(out _);
                bool started = losslessPid == 0;
                if (started)
                {
                    losslessPid = await StartAsync(behind: window);
                    if (losslessPid == 0) { Record(session, LosslessOutcome.DidNotStart); return LosslessOutcome.DidNotStart; }
                }
                return await PressForAsync(game, window, session, losslessPid, shortcut, tag, toScale: auto || started, justStarted: auto || started);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] {tag}: failed: {ex.Message}");
                if (session != null) Record(session, LosslessOutcome.DidNotStart);
                return LosslessOutcome.DidNotStart;
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        /// <summary>
        /// Put the game back in front, look, and press the Scale shortcut unless that would stop what is wanted
        /// (LosslessScalingRules.BeforePress). Scaling asked for is then looked after for a while (<see cref="KeepOnAsync"/>).
        /// </summary>
        /// <param name="toScale">Scaling is to be on after this; false: the player asked for the press itself, on or off.</param>
        /// <param name="justStarted">The game or Lossless Scaling has just started, so Auto Scale may be about to act.</param>
        private static async Task<LosslessOutcome> PressForAsync(Game game, IntPtr window, string session, int losslessPid, LosslessShortcut shortcut, string tag, bool toScale, bool justStarted)
        {
            int keep = Interlocked.Increment(ref _keepSeq); // whatever was looked after before, this replaces it
            if (!await ReturnToGameAsync(window))
            {
                DebugLogger.Log($"[Lossless] {tag}: {game.Name} isn't in front; not pressing");
                Record(session, LosslessOutcome.NotInFront);
                return LosslessOutcome.NotInFront;
            }
            var autoScale = justStarted ? LosslessScalingRules.AutoScaleFor(ReadSettings().Text, ProcessPath(WindowProcess(window)), WindowTitle(window)) : default;
            bool looksScaled = SeemsScaling(losslessPid, window);
            // Auto Scale in the profile for all games: whether it acts on this one isn't known, so it gets the time to.
            if (toScale && !looksScaled && autoScale is { On: true, Own: false })
            {
                var since = DateTime.UtcNow;
                while (!looksScaled && DateTime.UtcNow - since < autoScale.Delay + TimeSpan.FromSeconds(3))
                {
                    await Task.Delay(250);
                    looksScaled = SeemsScaling(losslessPid, window);
                }
                if (!looksScaled && !await ReturnToGameAsync(window)) { Record(session, LosslessOutcome.NotInFront); return LosslessOutcome.NotInFront; }
            }
            var next = LosslessScalingRules.BeforePress(toScale, looksScaled, autoScale is { On: true, Own: true });
            if (next != LosslessPress.Press)
            {
                DebugLogger.Log($"[Lossless] {tag}: {(next == LosslessPress.AlreadyOn ? $"{game.Name} already looks scaled" : $"Auto Scale is on in {game.Name}'s own profile")}; not pressing");
                Record(session, LosslessOutcome.AlreadyScaling, losslessPid);
                if (next == LosslessPress.LeaveToAutoScale) _ = LogOutputAsync(losslessPid, window, autoScale.Delay);
                return LosslessOutcome.AlreadyScaling;
            }
            Press(shortcut.Combo);
            Record(session, LosslessOutcome.Asked, losslessPid, pressed: true, scalingBefore: looksScaled ? true : toScale ? false : null);
            bool on;
            lock (Gate) on = LosslessScalingRules.AskedToScale(Sessions[session].Presses);
            DebugLogger.Log($"[Lossless] {tag}: pressed {shortcut.Raw ?? "Ctrl + Alt + S"} for {game.Name} (asking to {(on ? "scale" : "stop")})");
            _ = LogOutputAsync(losslessPid, window);
            if (on) _ = Task.Run(() => KeepOnAsync(game, window, session, losslessPid, shortcut, keep));
            return LosslessOutcome.Asked;
        }

        private static int _keepSeq;

        /// <summary>
        /// Look after scaling Scarlett asked for while the game starts: a game that loses the front or changes its window then
        /// makes Lossless Scaling stop. <see cref="LosslessKeepOn"/> says when to press again. Ends with the next request
        /// from the menu, the widget or another game, and when Lossless Scaling closes.
        /// </summary>
        private static async Task KeepOnAsync(Game game, IntPtr window, string session, int losslessPid, LosslessShortcut shortcut, int keep)
        {
            try
            {
                int gamePid = WindowProcess(window);
                var keys = KeyCombo.Keys(shortcut.Combo);
                var rule = new LosslessKeepOn();
                var watch = Stopwatch.StartNew();
                while (true)
                {
                    bool acted = false;
                    for (int i = 0; i < 6; i++) // the player's own press of the shortcut, held for a moment, between two looks
                    {
                        await Task.Delay(30);
                        acted |= keys.Count > 0 && keys.All(k => (GetAsyncKeyState(k) & 0x8000) != 0);
                    }
                    if (keep != Volatile.Read(ref _keepSeq) || RunningPid != losslessPid) return;
                    var front = LaunchMonitor.Foreground;
                    int frontPid = WindowProcess(front);
                    bool inFront = frontPid != 0 && frontPid == gamePid;
                    var look = new LosslessLook(watch.Elapsed, SeemsScaling(losslessPid, inFront ? front : window), inFront, front.ToInt64(),
                        GetWindowRect(front, out var r) ? new ScreenBox(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default, acted || frontPid == losslessPid);
                    var next = rule.Next(look);
                    if (next == LosslessNext.Done) return;
                    if (next != LosslessNext.PressAgain) continue;
                    if (Interlocked.Exchange(ref _busy, 1) == 1) return; // a request of the player's is under way
                    try
                    {
                        if (keep != Volatile.Read(ref _keepSeq) || !GameSession.IsForeground(front) || SeemsScaling(losslessPid, front)) return;
                        Press(shortcut.Combo);
                        Record(session, LosslessOutcome.Asked, losslessPid, pressed: true, scalingBefore: false);
                        DebugLogger.Log($"[Lossless] scaling {game.Name} stopped by itself; pressed {shortcut.Raw ?? "Ctrl + Alt + S"} again");
                    }
                    finally { Interlocked.Exchange(ref _busy, 0); }
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] looking after scaling failed: {ex.Message}"); }
        }

        /// <summary>
        /// Start it as if opened from the desktop, through Explorer: a program Scarlett starts itself runs in Scarlett's
        /// package context, where Windows keeps new files it writes under AppData in a private copy, and Lossless Scaling's
        /// settings must stay its own. Started directly only when that didn't work. Waits until it has had time to set up
        /// its shortcut. Returns its process id, or 0.
        /// </summary>
        /// <param name="behind">
        /// The game it is started for, which stays in view and in front: Lossless Scaling starts minimized, and a window it
        /// opens all the same is minimized as soon as it shows. Zero: the player opens it, to see it.
        /// </param>
        private static async Task<int> StartAsync(IntPtr behind)
        {
            var exe = ExePath;
            if (exe == null || !File.Exists(exe)) { DebugLogger.Log("[Lossless] not found; can't start it"); return 0; }
            var settings = ReadSettings();
            if (settings.Admin) DebugLogger.Log("[Lossless] it starts as admin: Windows may ask first");
            bool quiet = behind != IntPtr.Zero;
            int opened = Volatile.Read(ref _openSeq);
            var poll = TimeSpan.FromMilliseconds(quiet ? 50 : 250);
            var open = quiet ? MinimizedShortcut(exe) ?? exe : exe;
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{open}\"") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] starting it through Explorer failed: {ex.Message}"); }
            int pid = await WaitForProcessAsync(TimeSpan.FromSeconds(8), poll);
            if (pid == 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(exe, quiet ? LosslessScalingRules.StartMinimized : "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
                    DebugLogger.Log("[Lossless] started it directly");
                }
                catch (Exception ex) { DebugLogger.Log($"[Lossless] starting it failed: {ex.Message}"); return 0; }
                pid = await WaitForProcessAsync(TimeSpan.FromSeconds(10), poll);
                if (pid == 0) { DebugLogger.Log("[Lossless] it didn't start"); return 0; }
            }
            // Its window shows, or is there minimized, once it is set up (it registers the shortcut then); one kept in the tray never shows.
            bool toTray = quiet && LosslessScalingRules.MinimizesToTray(settings.Text);
            var since = Stopwatch.StartNew();
            var up = new Stopwatch();
            var game = new KeptInFront(behind);
            while (up.Elapsed < TimeSpan.FromMilliseconds(1500))
            {
                var windows = TopWindows(pid);
                if (!up.IsRunning && (since.Elapsed > TimeSpan.FromSeconds(6) || windows.Any(w => LosslessScalingRules.IsUp(w.Visible, toTray && WindowTitle(w.Hwnd) != null, w.Box, toTray)))) up.Start();
                if (quiet && opened == Volatile.Read(ref _openSeq)) game.Keep(pid, windows);
                await Task.Delay(quiet ? 15 : 250); // while its window may come up, as often as the screen is drawn
            }
            _runningCache = default;
            DebugLogger.Log($"[Lossless] started (process {pid}){(quiet ? $"; {game}" : "")}");
            return pid;
        }

        private static int _openSeq;

        /// <summary>
        /// A shortcut that starts it minimized: Explorer passes on no arguments of its own. In Scarlett's own folder, by the
        /// path Explorer finds it at. Null when it can't be written (it then starts with its window, minimized as it shows).
        /// </summary>
        private static string? MinimizedShortcut(string exe)
        {
            try
            {
                var lnk = Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "Lossless Scaling.lnk");
                ShortcutTarget.WriteMinimized(lnk, exe, LosslessScalingRules.StartMinimized);
                return lnk;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] no shortcut to start it minimized: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Keeps the game in view and in front while Lossless Scaling starts. Does nothing where its window stays minimized;
        /// fails harmlessly when it runs as admin.
        /// </summary>
        private sealed class KeptInFront(IntPtr window)
        {
            private readonly HashSet<IntPtr> _minimized = new();
            private readonly Stopwatch _asked = new();
            private int _times;

            public void Keep(int pid, List<(IntPtr Hwnd, bool Visible, ScreenBox Box)> windows)
            {
                var front = LaunchMonitor.Foreground;
                foreach (var w in windows)
                {
                    if (!LosslessScalingRules.InTheWay(w.Visible, IsIconic(w.Hwnd), IsTopmost(w.Hwnd))) continue;
                    // Not waiting for it: it is busy starting. The one in front hands the front on; another must not take it.
                    ShowWindowAsync(w.Hwnd, w.Hwnd == front ? 6 /* SW_MINIMIZE */ : 7 /* SW_SHOWMINNOACTIVE */);
                    _minimized.Add(w.Hwnd);
                }
                // A window that opens minimized can take the front too. Asked a few times only: Windows may not allow it.
                if (WindowProcess(front) != pid || IsTopmost(front) || _times >= 5 || _asked.IsRunning && _asked.ElapsedMilliseconds < 200) return;
                _asked.Restart();
                if (_times++ == 0) LaunchMonitor.BringToFront(window);
                else Activate(window);
            }

            public override string ToString() => $"windows minimized as they opened: {_minimized.Count}, front taken back: {_times}";
        }

        private static async Task<int> WaitForProcessAsync(TimeSpan limit, TimeSpan poll)
        {
            var since = DateTime.UtcNow;
            while (DateTime.UtcNow - since < limit)
            {
                int pid = RunningProcess(out _);
                if (pid != 0) return pid;
                await Task.Delay(poll);
            }
            return 0;
        }

        /// <summary>Open Lossless Scaling's own window (for its profiles, frame generation and scaling settings): bring it back, or start it.</summary>
        public static void Open(TimeSpan delay) => _ = Task.Run(() => OpenAsync(delay));

        private static async Task OpenAsync(TimeSpan delay)
        {
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay);
                Interlocked.Increment(ref _openSeq); // one just starting for a game isn't kept out of sight any more
                int pid = RunningProcess(out _);
                if (pid == 0) { await StartAsync(behind: IntPtr.Zero); return; }
                // Its main window: the biggest, shown or hidden in the tray.
                var main = TopWindows(pid).Where(w => w.Box.Width >= 320 && w.Box.Height >= 200)
                    .OrderByDescending(w => (long)w.Box.Width * w.Box.Height).FirstOrDefault();
                if (main.Hwnd == IntPtr.Zero)
                {
                    // Nothing to show: opening the program again lets it bring up its own window.
                    if (ExePath is { } exe) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = true })?.Dispose();
                    DebugLogger.Log("[Lossless] asked it to show its window");
                    return;
                }
                if (!main.Visible) ShowWindow(main.Hwnd, 5 /* SW_SHOW */);
                if (IsIconic(main.Hwnd)) ShowWindow(main.Hwnd, 9 /* SW_RESTORE */);
                Activate(main.Hwnd);
                DebugLogger.Log($"[Lossless] opened its window (in front: {GameSession.IsForeground(main.Hwnd)})");
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] opening it failed: {ex.Message}"); }
        }

        /// <summary>Put the game back in front (starting Lossless Scaling can take it) and say whether it is.</summary>
        private static async Task<bool> ReturnToGameAsync(IntPtr window)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (GameSession.IsForeground(window)) return true;
                if (attempt == 0) LaunchMonitor.BringToFront(window);
                else Activate(window);
                await Task.Delay(400);
            }
            return GameSession.IsForeground(window);
        }

        /// <summary>
        /// Windows only hands the front to the process that had the last input: a released Alt counts (the same rule
        /// App.TakeForeground works with), then the window is asked again.
        /// </summary>
        private static void Activate(IntPtr hwnd)
        {
            LaunchMonitor.BringToFront(hwnd);
            if (GameSession.IsForeground(hwnd)) return;
            GameSession.SetMappedKey(0x12, down: true);
            GameSession.SetMappedKey(0x12, down: false);
            SetForegroundWindow(hwnd);
        }

        /// <summary>
        /// Press the shortcut for the window in front: modifiers, then the key, held ~60 ms (as GameSession.TapKey does, so
        /// a program that checks the keyboard once per frame sees it), then released in reverse.
        /// </summary>
        private static void Press(int combo)
        {
            var keys = KeyCombo.Keys(combo);
            foreach (var key in keys) GameSession.SetMappedKey(key, down: true);
            Thread.Sleep(60);
            for (int i = keys.Count - 1; i >= 0; i--) GameSession.SetMappedKey(keys[i], down: false);
        }

        /// <summary>For the log: whether an output window shows up after asking (a guess: see LooksLikeScalingOutput).</summary>
        private static async Task LogOutputAsync(int losslessPid, IntPtr window, TimeSpan autoScaleDelay = default)
        {
            var wait = autoScaleDelay + TimeSpan.FromSeconds(2.5);
            await Task.Delay(wait);
            try { DebugLogger.Log(FormattableString.Invariant($"[Lossless] output window seen {wait.TotalSeconds:0.#} s later: {SeemsScaling(losslessPid, window)}")); }
            catch { }
        }

        /// <summary>A Lossless Scaling window covers the game's display, always on top: it looks to be scaling.</summary>
        private static bool SeemsScaling(int losslessPid, IntPtr gameWindow)
        {
            if (DisplayOf(gameWindow) is not { } display) return false;
            return TopWindows(losslessPid, owned: true).Any(w => // one kept off the taskbar can belong to a hidden window
                LosslessScalingRules.LooksLikeScalingOutput(w.Visible, IsIconic(w.Hwnd), IsTopmost(w.Hwnd), w.Box, display));
        }

        // ── Frame generation ────────────────────────────────────────────

        /// <summary>Scarlett switching frame generation for a game (Busy, to Target), or how its last switch ended.</summary>
        internal sealed record FrameGenStatus(string GameKey, int Target, bool Busy, LosslessFrameGenProblem Problem, DateTime At);

        /// <summary>
        /// What Scarlett last started Lossless Scaling with: its process, the multiplier (or Adaptive, with its target) and LSFG
        /// version its settings held for the game, and the game session.
        /// </summary>
        private sealed record AppliedFrameGen(int LosslessPid, int Multiplier, int Target, int Lsfg, string GameKey, string Session);

        private static volatile FrameGenStatus? _fgStatus;
        private static volatile AppliedFrameGen? _applied;
        private static int _fgSeq;
        private static readonly SemaphoreSlim FrameGenGate = new(1, 1);

        /// <summary>The frame generation Scarlett last applied for a game (0: off, or never chosen in Scarlett).</summary>
        public static int ChosenFrameGen(Game game) =>
            SettingsStore.Data.LosslessFrameGen.TryGetValue(game.Key, out var x) ? LosslessScalingRules.FrameGenChoice(x, AdaptiveOn) : 0;

        /// <summary>
        /// The multiplier Lossless Scaling is generating frames at for this game, as far as Scarlett knows: it set the
        /// settings, started this copy of Lossless Scaling and its last press for the game's session asked it to scale.
        /// 0 otherwise (including when it was changed or stopped in Lossless Scaling itself, which Scarlett can't see).
        /// </summary>
        public static int ActiveFrameGen(Game game, IntPtr window)
        {
            var a = _applied;
            if (a == null || a.Multiplier == 0 || a.GameKey != game.Key) return 0;
            int pid = WindowProcess(window);
            if (pid == 0 || a.Session != LosslessScalingRules.SessionKey(game.Key, pid)) return 0;
            return IsScaling(a) ? a.Multiplier : 0;
        }

        /// <summary>For the overlay (any thread): the multiplier of frame generation Scarlett has on for the game it set it for, else 0.</summary>
        public static int FrameGenNow
        {
            get
            {
                var a = _applied;
                return a != null && a.Multiplier > 0 && IsScaling(a) ? a.Multiplier : 0;
            }
        }

        // ── Adaptive ────────────────────────────────────────────────────

        /// <summary>Adaptive, and what comes with it (the shared profile put back between games, the line on the frame rate limit), is on.</summary>
        public static bool AdaptiveOn => ExperimentalFeatures.IsOn(ExperimentalFeature.LosslessAdaptive);

        /// <summary>For the overlay (any thread): the frame rate Adaptive fills up to, while <see cref="FrameGenNow"/> is Adaptive; else 0.</summary>
        public static int AdaptiveTargetNow => FrameGenNow == LosslessScalingRules.Adaptive && _applied is { } a ? a.Target : 0;

        private static volatile Tuple<SettingsSeen, Version?, (int Pid, string? Title), bool>? _canAdapt;

        /// <summary>
        /// Adaptive can be chosen for this game: the installed Lossless Scaling has it, the game's profile can hold it and the
        /// screen's refresh rate is known. Which LSFG version it needs is LosslessScalingRules.AdaptiveWith's.
        /// </summary>
        public static bool CanAdapt(IntPtr window)
        {
            if (!AdaptiveOn) return false;
            var settings = ReadSettings();
            if (!settings.Editable || AdaptiveTargets(window).Count == 0) return false;
            var version = _exeVersion;
            var game = (Pid: WindowProcess(window), Title: WindowTitle(window));
            if (_canAdapt is { } c && ReferenceEquals(c.Item1, settings) && c.Item2 == version && c.Item3 == game) return c.Item4;
            bool can = LosslessScalingRules.CanAdapt(version, settings.Text, ProcessPath(game.Pid), game.Title);
            _canAdapt = Tuple.Create(settings, version, game, can);
            return can;
        }

        /// <summary>The target frame rates on the game's screen as it is now, the highest first.</summary>
        private static IReadOnlyList<int> AdaptiveTargets(IntPtr window)
        {
            int hz = CommandCenterBridge.CurrentRefreshHz(window);
            return LosslessScalingRules.AdaptiveTargets(hz, ScreenRates.FollowsNow(hz) ? ScreenRates.FastestNow(hz) : 0);
        }

        /// <summary>The most frames a second the game's screen shows now: its refresh rate, or with VRR a little below it. 0: not known.</summary>
        public static int ScreenFastest(IntPtr window) => AdaptiveTargets(window) is { Count: > 0 } targets ? targets[0] : 0;

        private static LosslessAdaptiveChoice AdaptiveChoice(Game game) =>
            SettingsStore.Data.LosslessAdaptive.TryGetValue(game.Key, out var c) ? c : new();

        /// <summary>The target Adaptive has for this game, on the screen as it is now.</summary>
        public static int AdaptiveTarget(Game game, IntPtr window) =>
            LosslessScalingRules.AdaptiveTarget(AdaptiveChoice(game).Target, AdaptiveTargets(window));

        /// <summary>The next target from <paramref name="current"/> for ‹ ›.</summary>
        public static int SteppedTarget(IntPtr window, int current, int dir) => LosslessScalingRules.SteppedTarget(current, AdaptiveTargets(window), dir);

        /// <summary>The game had Adaptive when frame generation was last on for it: switching it on again brings that back.</summary>
        public static bool HadAdaptive(Game game) => AdaptiveChoice(game).Last;

        private static bool KeepAdaptive(Game game, LosslessAdaptiveChoice choice)
        {
            if (AdaptiveChoice(game) == choice) return false;
            // Replaced, never changed in place: a save may be reading it.
            SettingsStore.Data.LosslessAdaptive = new(SettingsStore.Data.LosslessAdaptive) { [game.Key] = choice };
            return true;
        }

        /// <summary>Keep Adaptive's target for this game, for the next time it is applied.</summary>
        public static void KeepAdaptiveTarget(Game game, IntPtr window, int target)
        {
            if (KeepAdaptive(game, AdaptiveChoice(game) with { Target = LosslessScalingRules.KeptTarget(target, AdaptiveTargets(window)) })) SettingsStore.Save();
            DebugLogger.Log($"[Lossless] Adaptive's target for {game.Name}: {target}");
        }

        /// <summary>
        /// Choose Adaptive's target for this game. With Adaptive on it is switched at once, which restarts Lossless Scaling
        /// (true: go back to the game); else it is used the next time Adaptive goes on.
        /// </summary>
        public static bool SetAdaptiveTarget(Game game, IntPtr window, int target)
        {
            KeepAdaptiveTarget(game, window, target);
            int on = FrameGenStatusFor(game) is { Busy: true } busy ? busy.Target : ActiveFrameGen(game, window);
            if (on != LosslessScalingRules.Adaptive) return false;
            SetFrameGen(game, window, on, TimeSpan.Zero);
            return true;
        }

        /// <summary>
        /// Frame generation that is on for this game without a choice made here: Scarlett only asked Lossless Scaling to scale
        /// it, with what was set in its own window. Null: nothing is, or Scarlett can't tell.
        /// </summary>
        public static (bool Adaptive, string? Multiplier)? SetInLossless(Game game, IntPtr window)
        {
            if (!AdaptiveOn || ActiveFrameGen(game, window) > 0) return null;
            if (LastFor(game, window) is not (LosslessOutcome.Asked or LosslessOutcome.AlreadyScaling, true)) return null;
            var settings = ReadSettings();
            var front = (Pid: WindowProcess(window), Title: WindowTitle(window));
            if (_setIn is { } c && ReferenceEquals(c.Item1, settings) && c.Item2 == front) return c.Item3;
            var set = LosslessScalingRules.SetIn(settings.Text, ProcessPath(front.Pid), front.Title);
            _setIn = Tuple.Create(settings, front, set);
            return set;
        }

        private static volatile Tuple<SettingsSeen, (int Pid, string? Title), (bool Adaptive, string? Multiplier)?>? _setIn;

        // ── LSFG 3 or 4 ─────────────────────────────────────────────────

        private static volatile Tuple<SettingsSeen, Version?, bool>? _hasLsfg4;

        /// <summary>The installed Lossless Scaling has LSFG 4. Worked out once per settings file and version: the menu asks each second.</summary>
        private static bool HasLsfg4In(SettingsSeen settings)
        {
            var version = _exeVersion;
            if (_hasLsfg4 is { } h && ReferenceEquals(h.Item1, settings) && h.Item2 == version) return h.Item3;
            bool has = settings.Editable && LosslessScalingRules.SupportsLsfg4(version, settings.Text);
            _hasLsfg4 = Tuple.Create(settings, version, has);
            return has;
        }

        private static volatile Tuple<SettingsSeen, (int Pid, string? Title), LosslessLsfgSeen>? _lsfgSeen;

        /// <summary>What the settings file holds for the game in this window, read once per change of the file or the window's title.</summary>
        private static LosslessLsfgSeen LsfgSeen(SettingsSeen settings, IntPtr window)
        {
            var game = (Pid: WindowProcess(window), Title: WindowTitle(window));
            if (_lsfgSeen is { } c && ReferenceEquals(c.Item1, settings) && c.Item2 == game) return c.Item3;
            var seen = LosslessScalingRules.LsfgIn(settings.Text, ProcessPath(game.Pid), game.Title);
            _lsfgSeen = Tuple.Create(settings, game, seen);
            return seen;
        }

        /// <summary>
        /// The player can choose between LSFG 3 and 4 for this game: Lossless Scaling has both, its settings can be changed, and the game's profile isn't
        /// set to frame generation Scarlett doesn't know.
        /// </summary>
        public static bool CanChooseLsfg(IntPtr window)
        {
            var settings = ReadSettings();
            return settings.Editable && HasLsfg4In(settings) && !LsfgSeen(settings, window).Unknown;
        }

        private static LosslessLsfgChoice? KeptLsfg(string? profile) =>
            profile != null && SettingsStore.Data.LosslessLsfg.TryGetValue(profile, out var kept) ? kept : null;

        private static readonly object LsfgGate = new();

        /// <summary>The version last chosen in Scarlett and not written yet, with its profile. It goes before what Lossless Scaling saves as Scarlett closes it.</summary>
        private static (string Profile, int Lsfg)? _lsfgPick;

        private static int? LsfgPick(string? profile)
        {
            lock (LsfgGate) return _lsfgPick is { } p && p.Profile == profile ? p.Lsfg : null;
        }

        private static void DropLsfgPick(string? profile, int lsfg)
        {
            lock (LsfgGate) if (_lsfgPick is { } p && p.Profile == profile && p.Lsfg == lsfg) _lsfgPick = null;
        }

        /// <summary>Keep LSFG versions by profile (see <see cref="LosslessLsfgChoice"/>). Under <see cref="LsfgGate"/>; the table is replaced, never changed in place, as a save may be reading it.</summary>
        private static bool KeepLsfg(string profile, LosslessLsfgChoice choice)
        {
            if (KeptLsfg(profile) == choice) return false;
            SettingsStore.Data.LosslessLsfg = new(SettingsStore.Data.LosslessLsfg) { [profile] = choice };
            return true;
        }

        /// <summary>
        /// Keep what was chosen in Lossless Scaling itself, each time a changed file is read; that replaces a choice made here
        /// before. Scarlett doesn't watch the file: a version turned on and off again there between two reads isn't seen.
        /// </summary>
        private static void KeepLsfgNews(string text)
        {
            bool changed = false;
            lock (LsfgGate)
                foreach (var (profile, choice) in LosslessScalingRules.LsfgNews(text, SettingsStore.Data.LosslessLsfg))
                {
                    changed |= KeepLsfg(profile, choice);
                    if (choice.Seen == 0) continue; // turned off there: the version, and one waiting here, stay
                    if (_lsfgPick?.Profile == profile) _lsfgPick = null;
                    DebugLogger.Log($"[Lossless] LSFG {choice.Version} found in its settings for profile \"{profile}\"");
                }
            if (changed) SettingsStore.Save();
        }

        /// <summary>Scarlett wrote this version for a profile. A choice made here meanwhile stays the one to use next.</summary>
        /// <param name="version">The version chosen for the profile, where <paramref name="lsfg"/> was written for Adaptive only.</param>
        private static void KeepLsfgWritten(string? profile, int lsfg, int multiplier, int version)
        {
            if (profile == null) return;
            bool changed;
            lock (LsfgGate)
            {
                var written = LosslessScalingRules.LsfgWritten(lsfg, multiplier, version);
                if (_lsfgPick is { } p && p.Profile == profile)
                {
                    if (p.Lsfg == lsfg) _lsfgPick = null;
                    else written = written with { Version = p.Lsfg };
                }
                changed = KeepLsfg(profile, written);
            }
            if (changed) SettingsStore.Save();
        }

        /// <summary>
        /// The LSFG version to show for this game: the one Scarlett has running for it, else the one it would use
        /// (<see cref="Lsfg"/>), so a switch that failed doesn't show a version that isn't on.
        /// </summary>
        public static int ShownLsfg(Game game, IntPtr window) =>
            FrameGenStatusFor(game) is { Busy: true, Target: LosslessScalingRules.Adaptive } ? LosslessScalingRules.DefaultLsfg : // all it goes with
            FrameGenStatusFor(game) is not { Busy: true } && ActiveFrameGen(game, window) > 0 && _applied is { } a ? a.Lsfg : Lsfg(window);

        /// <summary>
        /// The LSFG version frame generation goes on with for this game, 3 or 4: the one Lossless Scaling's settings have in
        /// the profile it uses for the game, or the one chosen here since (LosslessScalingRules.LsfgFor).
        /// </summary>
        private static int Lsfg(IntPtr window)
        {
            var settings = ReadSettings();
            if (!HasLsfg4In(settings)) return LosslessScalingRules.DefaultLsfg;
            var seen = LsfgSeen(settings, window);
            return LosslessScalingRules.LsfgFor(seen, KeptLsfg(seen.Profile), true);
        }

        /// <summary>
        /// The version picked on the card or tile is a choice to make: it isn't the one shown, or not the one to be used next
        /// (another was chosen meanwhile and waits). Else a multiplier picked alone leaves the version to Lossless Scaling's settings.
        /// </summary>
        public static bool IsNewLsfg(Game game, IntPtr window, int lsfg) => lsfg != ShownLsfg(game, window) || lsfg != Lsfg(window);

        /// <summary>
        /// Choose LSFG 3 or 4 for the profile Lossless Scaling uses for this game. With frame generation on for the game it
        /// is switched at once, which restarts Lossless Scaling (true: go back to the game); else it is used the next time
        /// it goes on.
        /// </summary>
        public static bool SetLsfg(Game game, IntPtr window, int lsfg)
        {
            int on = FrameGenStatusFor(game) is { Busy: true } busy ? busy.Target : ActiveFrameGen(game, window);
            if (on > 0)
            {
                // Adaptive can't go along to a version Scarlett doesn't set it with: a multiplier takes its place.
                SetFrameGen(game, window, LosslessScalingRules.Fitting(on, LosslessScalingRules.AdaptiveWith(lsfg)), TimeSpan.Zero, lsfg);
                return true;
            }
            ChooseLsfg(window, lsfg);
            return false;
        }

        private static void ChooseLsfg(IntPtr window, int lsfg)
        {
            var seen = LsfgSeen(ReadSettings(), window);
            if (seen.Profile == null || seen.Unknown) return;
            bool changed;
            lock (LsfgGate)
            {
                _lsfgPick = (seen.Profile, lsfg);
                changed = KeepLsfg(seen.Profile, new LosslessLsfgChoice(lsfg, seen.Version));
            }
            if (changed) SettingsStore.Save();
            DebugLogger.Log($"[Lossless] LSFG {lsfg} chosen for profile \"{seen.Profile}\"");
        }

        private static bool IsScaling(AppliedFrameGen a)
        {
            if (a.LosslessPid == 0 || a.LosslessPid != RunningPid) return false;
            lock (Gate)
                return Sessions.TryGetValue(a.Session, out var s) && s.LosslessPid == a.LosslessPid && s.Last is LosslessOutcome.Asked or LosslessOutcome.AlreadyScaling
                       && LosslessScalingRules.AskedToScale(s.Presses);
        }

        /// <summary>A switch in progress for this game, or what went wrong with the last one (for a minute); null otherwise.</summary>
        public static FrameGenStatus? FrameGenStatusFor(Game game)
        {
            var s = _fgStatus;
            if (s == null || s.GameKey != game.Key) return null;
            if (s.Busy) return s;
            return s.Problem != LosslessFrameGenProblem.None && DateTime.UtcNow - s.At < TimeSpan.FromMinutes(1) ? s : null;
        }

        /// <summary>
        /// Set Lossless Scaling's frame generation for the game in front: Off, 2×, 3×, 4× or Adaptive. Remembered for the game at
        /// once; applied <see cref="LosslessScalingRules.FrameGenSettle"/> after the last change (a later change replaces
        /// one still waiting), off the UI thread, one switch at a time. See <see cref="SwitchAsync"/>.
        /// </summary>
        /// <param name="lsfg">The LSFG version chosen with it (3 or 4), or null to keep the one the game's profile has.</param>
        public static void SetFrameGen(Game game, IntPtr window, int multiplier, TimeSpan delay, int? lsfg = null)
        {
            // Kept at once: a later choice of only a multiplier may replace this one before it is applied, and uses it then.
            if (lsfg is int chosen) ChooseLsfg(window, chosen);
            // One chosen before and still waiting goes along: the switch it came with may be closing Lossless Scaling right
            // now, which saves the version in its window over it.
            else lsfg = LsfgPick(LsfgSeen(ReadSettings(), window).Profile);
            multiplier = LosslessScalingRules.FrameGenChoice(multiplier, AdaptiveOn);
            var d = SettingsStore.Data;
            bool changed = !d.LosslessFrameGen.TryGetValue(game.Key, out int was) || was != multiplier;
            if (AdaptiveOn && multiplier > 0) changed |= KeepAdaptive(game, AdaptiveChoice(game) with { Last = multiplier == LosslessScalingRules.Adaptive });
            d.LosslessFrameGen[game.Key] = multiplier;
            if (changed) SettingsStore.Save();
            DebugLogger.Log($"[Lossless] frame generation for {game.Name}: {Describe(multiplier)} chosen");
            Switch(game, window, multiplier, lsfg, auto: false, delay + LosslessScalingRules.FrameGenSettle);
        }

        private static string Describe(int multiplier) => multiplier == LosslessScalingRules.Adaptive ? "adaptive" : multiplier > 0 ? $"{multiplier}×" : "off";
        private static string Describe(int multiplier, int lsfg, int target = 0) =>
            multiplier > 0 ? $"LSFG {lsfg} {Describe(multiplier)}{(multiplier == LosslessScalingRules.Adaptive ? $" to {target}" : "")}" : "off";

        private static void Switch(Game game, IntPtr window, int multiplier, int? lsfg, bool auto, TimeSpan delay)
        {
            int seq = Interlocked.Increment(ref _fgSeq);
            _fgStatus = new FrameGenStatus(game.Key, multiplier, true, LosslessFrameGenProblem.None, DateTime.UtcNow);
            _ = Task.Run(() => FrameGenAsync(game, window, multiplier, lsfg, auto, seq, delay));
        }

        private static bool Superseded(int seq) => seq != Volatile.Read(ref _fgSeq);

        private static async Task FrameGenAsync(Game game, IntPtr window, int multiplier, int? lsfg, bool auto, int seq, TimeSpan delay)
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            if (Superseded(seq)) return; // a later choice replaced this one before it started
            await FrameGenGate.WaitAsync();
            bool held = false;
            var problem = LosslessFrameGenProblem.None;
            try
            {
                if (Superseded(seq)) return;
                // Not while a plain Scale request is pressing keys.
                var since = DateTime.UtcNow;
                while (!(held = Interlocked.CompareExchange(ref _busy, 1, 0) == 0))
                {
                    if (DateTime.UtcNow - since > TimeSpan.FromSeconds(10)) { DebugLogger.Log("[Lossless] frame gen: still busy with a Scale request; not switched"); return; }
                    await Task.Delay(250);
                }
                var watch = Stopwatch.StartNew();
                problem = await SwitchAsync(game, window, multiplier, lsfg, auto, seq);
                DebugLogger.Log($"[Lossless] {(auto ? "auto" : "frame gen")}: {game.Name} {Describe(multiplier)} {(problem == LosslessFrameGenProblem.None ? "done" : "failed: " + problem)} in {watch.ElapsedMilliseconds} ms{(Superseded(seq) ? " (a newer choice follows)" : "")}");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] frame gen: failed: {ex.Message}");
                problem = LosslessFrameGenProblem.SettingsUnchanged;
            }
            finally
            {
                if (held) Interlocked.Exchange(ref _busy, 0);
                if (!Superseded(seq)) _fgStatus = new FrameGenStatus(game.Key, multiplier, false, problem, DateTime.UtcNow);
                FrameGenGate.Release();
            }
        }

        /// <summary>
        /// One switch. Lossless Scaling reads its settings only as it starts and writes them back as it closes, so:
        /// close it if it runs (which also stops scaling), change frame generation in the profile it uses for the game,
        /// start it again, put the game back in front and press the Scale shortcut. Off leaves it closed, unless that
        /// profile also upscales and it was scaling the game. When Scarlett already started it with this frame
        /// generation for the game, only the shortcut is pressed (if Scarlett hasn't asked it to scale yet). As a game starts,
        /// one the player opened stays open too when its settings hold the choice (LosslessScalingRules.HeldAtStart).
        /// A newer choice waiting stops this one between steps. The LSFG version is the one chosen, else the one the game's
        /// profile has once Lossless Scaling has closed (and saved what was changed in its window). A profile set to frame
        /// generation Scarlett doesn't know is left alone, with Lossless Scaling as it was.
        /// </summary>
        private static async Task<LosslessFrameGenProblem> SwitchAsync(Game game, IntPtr window, int multiplier, int? lsfg, bool auto, int seq)
        {
            string tag = auto ? "auto" : "frame gen";
            if (!IsAlive(window)) window = GameSession.MainWindow(game);
            int gamePid = WindowProcess(window);
            if (gamePid == 0) { DebugLogger.Log($"[Lossless] {tag}: {game.Name} has no window"); return LosslessFrameGenProblem.NotInFront; }
            string session = LosslessScalingRules.SessionKey(game.Key, gamePid);
            var shortcut = Shortcut;
            if (multiplier > 0 && shortcut.Combo == 0)
            {
                DebugLogger.Log($"[Lossless] {tag}: can't press its shortcut ({shortcut.Raw})");
                Record(session, LosslessOutcome.NoShortcut);
                return LosslessFrameGenProblem.NoShortcut;
            }
            string? exe = ProcessPath(gamePid);
            string? title = WindowTitle(window);
            int running = RunningProcess(out _);
            bool wasScaling;
            lock (Gate)
                wasScaling = running != 0 && Sessions.TryGetValue(session, out var s) && s.LosslessPid == running
                             && s.Last is LosslessOutcome.Asked or LosslessOutcome.AlreadyScaling && LosslessScalingRules.AskedToScale(s.Presses);

            var profile = LosslessScalingRules.LsfgIn(ReadSettings().Text, exe, title);
            if (profile.Unknown)
            {
                DebugLogger.Log($"[Lossless] {tag}: profile \"{profile.Profile}\" has frame generation Scarlett doesn't know; left alone");
                return LosslessFrameGenProblem.SettingsUnchanged;
            }

            // Chosen here and not written yet: it goes before what Lossless Scaling, closed below, saves from its window.
            lsfg ??= LsfgPick(profile.Profile);
            bool adaptive = multiplier == LosslessScalingRules.Adaptive;
            int target = adaptive ? AdaptiveTarget(game, window) : 0;
            // Adaptive goes with LSFG 3 only, whatever the profile is set to.
            int WithLsfg() => adaptive ? LosslessScalingRules.DefaultLsfg : lsfg ?? Lsfg(window);

            // Started by Scarlett with this frame generation already: at most a press.
            var applied = _applied;
            if (running != 0 && applied != null && applied.LosslessPid == running && applied.Multiplier == multiplier && applied.GameKey == game.Key
                && applied.Target == target && (multiplier == 0 || applied.Lsfg == WithLsfg()))
            {
                if (multiplier > 0) DropLsfgPick(profile.Profile, applied.Lsfg); // it is on
                if (wasScaling || multiplier == 0) { DebugLogger.Log($"[Lossless] {tag}: already {Describe(multiplier)}"); return LosslessFrameGenProblem.None; }
                _applied = applied with { Session = session };
                return await ScaleAsync(game, window, session, running, shortcut, tag, justStarted: auto);
            }

            // The game starts and Lossless Scaling, opened by the player, has these settings already: nothing to restart it for.
            if (auto && running != 0 && LosslessScalingRules.HeldAtStart(ReadSettings().Text, exe, title, multiplier, WithLsfg(), target))
            {
                int version = WithLsfg();
                // A profile of the game's own can have another target.
                if (adaptive) target = LosslessScalingRules.AdaptiveIn(ReadSettings().Text, exe, title) ?? target;
                DebugLogger.Log($"[Lossless] auto: its settings have {Describe(multiplier, version, target)} for {game.Name} already; left running (process {running})");
                DropLsfgPick(profile.Profile, version);
                _applied = new AppliedFrameGen(running, multiplier, target, version, game.Key, session);
                return await ScaleAsync(game, window, session, running, shortcut, tag, justStarted: true);
            }

            if (running != 0)
            {
                DebugLogger.Log($"[Lossless] {tag}: closing it (process {running}) to change its settings{(wasScaling ? "; it was scaling the game" : "")}");
                if (!await CloseAsync(running)) return LosslessFrameGenProblem.CouldNotClose;
            }
            if (Superseded(seq)) return LosslessFrameGenProblem.None;

            var (problem, upscales, written, on, heldTarget) = WriteFrameGen(exe, title, multiplier, lsfg, target, auto, out var undo);
            if (problem != LosslessFrameGenProblem.None)
            {
                // Put it back as it was: running, and scaling if it was.
                if (running != 0 && !Superseded(seq) && await StartAsync(behind: window) is int again and not 0 && wasScaling)
                    await ScaleAsync(game, window, session, again, shortcut, tag, justStarted: true);
                return problem;
            }
            if (Superseded(seq)) return LosslessFrameGenProblem.None;

            if (multiplier == 0 && !(upscales && wasScaling))
            {
                _applied = null;
                if (running != 0) Record(session, LosslessOutcome.None);
                DebugLogger.Log($"[Lossless] {tag}: frame generation off; Lossless Scaling left closed");
                return LosslessFrameGenProblem.None;
            }

            int pid = await StartAsync(behind: window);
            if (pid == 0)
            {
                if (adaptive) undo?.Invoke(); // in case it was the settings it wouldn't start with
                Record(session, LosslessOutcome.DidNotStart);
                return LosslessFrameGenProblem.DidNotStart;
            }
            _applied = multiplier > 0 && on == 0 ? null : new AppliedFrameGen(pid, on, heldTarget, written, game.Key, session);
            if (Superseded(seq)) return LosslessFrameGenProblem.None;
            return await ScaleAsync(game, window, session, pid, shortcut, tag, justStarted: true);
        }

        /// <summary>Back to the game with scaling on: pressed for, unless it is on already or Auto Scale sees to it.</summary>
        private static async Task<LosslessFrameGenProblem> ScaleAsync(Game game, IntPtr window, string session, int losslessPid, LosslessShortcut shortcut, string tag, bool justStarted)
        {
            if (shortcut.Combo == 0) { Record(session, LosslessOutcome.NoShortcut); return LosslessFrameGenProblem.NoShortcut; }
            var outcome = await PressForAsync(game, window, session, losslessPid, shortcut, tag, toScale: true, justStarted);
            return outcome == LosslessOutcome.NotInFront ? LosslessFrameGenProblem.NotInFront : LosslessFrameGenProblem.None;
        }

        /// <summary>
        /// Close Lossless Scaling so it writes its settings and exits: WM_CLOSE to its main window, as its close button
        /// does. One set to close to the tray only hides, and is then ended (losing only changes made in its window since
        /// it last saved). Windows doesn't let Scarlett close or end it when it runs as admin.
        /// </summary>
        private static async Task<bool> CloseAsync(int pid)
        {
            var windows = TopWindows(pid);
            static long Area((IntPtr Hwnd, bool Visible, ScreenBox Box) w) => (long)w.Box.Width * w.Box.Height;
            // Its main window: the biggest that isn't the always-on-top scaled output.
            var main = windows.Where(w => !IsTopmost(w.Hwnd) && w.Box.Width >= 320 && w.Box.Height >= 200).OrderByDescending(Area).FirstOrDefault();
            if (main.Hwnd == IntPtr.Zero) main = windows.OrderByDescending(Area).FirstOrDefault();
            bool posted = main.Hwnd != IntPtr.Zero && PostMessage(main.Hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            if (!posted) DebugLogger.Log($"[Lossless] couldn't ask it to close (window {main.Hwnd}, error {Marshal.GetLastWin32Error()})");
            if (posted && await WaitForExitAsync(pid, TimeSpan.FromSeconds(4)))
            {
                DebugLogger.Log("[Lossless] closed it");
                await Task.Delay(300); // its settings are written as it exits
                _runningCache = default;
                return true;
            }
            DebugLogger.Log($"[Lossless] it is still running{(posted ? " (it closes to the tray?)" : "")}; ending it");
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
            }
            catch (ArgumentException) { } // already gone
            catch (InvalidOperationException) { } // ended as it was asked to
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] ending it failed{(ReadSettings().Admin ? " (it runs as admin)" : "")}: {ex.Message}");
                return false;
            }
            bool gone = await WaitForExitAsync(pid, TimeSpan.FromSeconds(3));
            _runningCache = default;
            DebugLogger.Log(gone ? "[Lossless] ended it" : "[Lossless] it didn't end");
            return gone;
        }

        private static async Task<bool> WaitForExitAsync(int pid, TimeSpan limit)
        {
            var since = DateTime.UtcNow;
            while (DateTime.UtcNow - since < limit)
            {
                if (!IsRunning(pid)) return true;
                await Task.Delay(200);
            }
            return !IsRunning(pid);
        }

        private static bool IsRunning(int pid)
        {
            var found = Process.GetProcessesByName(LosslessScalingRules.ProcessName);
            try { return found.Any(p => p.Id == pid); }
            finally { foreach (var p in found) p.Dispose(); }
        }

        /// <summary>
        /// Change frame generation in Settings.xml while Lossless Scaling is closed (see LosslessScalingRules.WithFrameGeneration):
        /// a copy of the file as it was is kept once (Settings.xml.scarlett-backup, never replaced), the file is rewritten in
        /// place with its own encoding, then read back to check. Returns why it couldn't, whether the profile upscales, and
        /// the LSFG version: <paramref name="chosen"/>, else the one the profile has, kept for it while frame generation is off.
        /// As a game starts (<paramref name="auto"/>) its own profile is only read (LosslessScalingRules.AtStart): Lossless Scaling
        /// may have saved the player's changes to it as Scarlett closed it. On is the multiplier the profile holds after this
        /// (Adaptive with the target it holds), 0 for off or one Scarlett can't tell.
        /// </summary>
        /// <param name="undo">Puts the file back as it was, while nothing else has changed it since; null: nothing was written.</param>
        private static (LosslessFrameGenProblem Problem, bool Upscales, int Lsfg, int On, int Target) WriteFrameGen(string? exe, string? title, int multiplier, int? chosen, int target, bool auto, out Action? undo)
        {
            undo = null;
            bool adaptive = multiplier == LosslessScalingRules.Adaptive;
            var path = SettingsPath;
            try
            {
                if (!File.Exists(path))
                {
                    DebugLogger.Log($"[Lossless] no settings file at {path}; frame generation not changed");
                    return (LosslessFrameGenProblem.SettingsUnchanged, false, LosslessScalingRules.DefaultLsfg, 0, 0);
                }
                var bytes = ReadShared(path);
                var (text, bom, encoding) = Decode(bytes);
                var seen = LosslessScalingRules.LsfgIn(text, exe, title);
                bool lsfg4 = LosslessScalingRules.SupportsLsfg4(_exeVersion, text);
                int version = lsfg4 && chosen is int c ? c : LosslessScalingRules.LsfgFor(seen, KeptLsfg(seen.Profile), lsfg4);
                int lsfg = adaptive ? LosslessScalingRules.DefaultLsfg : version;
                if (auto && LosslessScalingRules.AtStart(text, exe, title, multiplier, lsfg) != LosslessAtStart.Write)
                {
                    int heldTarget = AdaptiveOn ? LosslessScalingRules.AdaptiveIn(text, exe, title) ?? 0 : 0;
                    int held = heldTarget > 0 ? LosslessScalingRules.Adaptive : LosslessScalingRules.FrameGenerationIn(text, exe, title).Multiplier is int h and >= 2 and <= 4 ? h : 0;
                    DebugLogger.Log($"[Lossless] {path}: profile \"{seen.Profile}\" left as it is ({(held > 0 ? Describe(held, seen.Version, heldTarget) : "off, or set in Lossless Scaling")})");
                    return (LosslessFrameGenProblem.None, false, seen.Version, held, heldTarget);
                }
                var edit = LosslessScalingRules.WithFrameGeneration(text, exe, title, multiplier, lsfg, target);
                if (edit.Problem != null)
                {
                    DebugLogger.Log($"[Lossless] not changing {path}: {edit.Problem}");
                    return (LosslessFrameGenProblem.SettingsUnchanged, false, LosslessScalingRules.DefaultLsfg, 0, 0);
                }
                if (!edit.Changed)
                {
                    if (lsfg4) KeepLsfgWritten(seen.Profile, lsfg, multiplier, version);
                    DebugLogger.Log($"[Lossless] {path}: profile \"{edit.Profile}\" already has frame generation {Describe(multiplier, lsfg, target)}");
                    return (LosslessFrameGenProblem.None, edit.Upscales, lsfg, multiplier, target);
                }

                WriteSettings(path, bytes, bom, encoding.GetBytes(edit.Xml!));
                var (shared, lsfgKept) = (SettingsStore.Data.LosslessShared, KeptLsfg(seen.Profile));
                undo = () =>
                {
                    if (!PutSettingsBack(path, bytes, edit.Xml!)) return;
                    SettingsStore.Data.LosslessShared = shared;
                    if (lsfgKept != null) lock (LsfgGate) KeepLsfg(seen.Profile!, lsfgKept);
                    SettingsStore.Save();
                };

                var back = Decode(ReadShared(path)).Text;
                var check = LosslessScalingRules.FrameGenerationIn(back, exe, title);
                int? targetBack = LosslessScalingRules.AdaptiveIn(back, exe, title);
                int lsfgBack = LosslessScalingRules.LsfgIn(back, exe, title).Version;
                bool ok = (adaptive ? targetBack == target : check.Multiplier == multiplier) && (multiplier == 0 || check.DrawFps == false && lsfgBack == lsfg);
                if (ok && lsfg4) KeepLsfgWritten(seen.Profile, lsfg, multiplier, version);
                if (ok) KeepShared(text, back);
                DebugLogger.Log($"[Lossless] wrote {path} ({back.Length} characters, was {text.Length}): profile \"{edit.Profile}\" frame generation {Describe(multiplier, lsfg, target)}"
                                + $"{(multiplier > 0 ? ", Draw FPS off" : "")}; read back: {(targetBack is int t ? Describe(LosslessScalingRules.Adaptive, lsfgBack, t) : check.Multiplier is int m ? Describe(m, lsfgBack) : "unknown")}, Draw FPS {check.DrawFps?.ToString() ?? "unknown"} ({(ok ? "ok" : "MISMATCH")})");
                _settings = null;
                return (ok ? LosslessFrameGenProblem.None : LosslessFrameGenProblem.SettingsUnchanged, edit.Upscales, lsfg, multiplier, target);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Lossless] changing {path} failed: {ex.Message}");
                return (LosslessFrameGenProblem.SettingsUnchanged, false, LosslessScalingRules.DefaultLsfg, 0, 0);
            }
        }

        /// <summary>
        /// The settings file rewritten in place: the existing file, so the change lands in the real one Lossless Scaling reads.
        /// A copy of it as it was before Scarlett's first change is kept (Settings.xml.scarlett-backup, never replaced).
        /// </summary>
        private static void WriteSettings(string path, byte[] before, byte[] bom, byte[] body)
        {
            var backup = path + ".scarlett-backup";
            if (!File.Exists(backup))
            {
                using (var copy = new FileStream(backup, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    copy.Write(before, 0, before.Length);
                DebugLogger.Log($"[Lossless] kept its settings as they were in {backup}");
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
            stream.Write(bom, 0, bom.Length);
            stream.Write(body, 0, body.Length);
            stream.SetLength(bom.Length + body.Length);
            stream.Flush(true);
            _settings = null;
        }

        /// <summary>Lossless Scaling didn't start with what was written: the file goes back as it was, unless it has changed since.</summary>
        private static bool PutSettingsBack(string path, byte[] before, string written)
        {
            try
            {
                if (Decode(ReadShared(path)).Text != written) return false;
                WriteSettings(path, before, Array.Empty<byte>(), before);
                DebugLogger.Log("[Lossless] it didn't start; its settings are as they were before");
                return true;
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] putting its settings back failed: {ex.Message}"); return false; }
        }

        // ── The shared profile, between games ───────────────────────────

        /// <summary>Scarlett changed the settings file: what the shared profile held before, where that was the player's, and what it holds now.</summary>
        private static void KeepShared(string before, string after)
        {
            if (!AdaptiveOn || LosslessScalingRules.SharedValues(before) is not { } was || LosslessScalingRules.SharedValues(after) is not { } now || was == now) return;
            var d = SettingsStore.Data;
            d.LosslessShared = LosslessScalingRules.SharedBefore(d.LosslessShared, was, d.LosslessFrameGen.Values.ToList()) with { Written = now };
            SettingsStore.Save();
        }

        private static LosslessValues? SharedToPutBack(IntPtr window) => !AdaptiveOn ? null
            : LosslessScalingRules.SharedToPutBack(SettingsStore.Data.LosslessShared, ReadSettings().Text, ProcessPath(WindowProcess(window)), WindowTitle(window));

        /// <summary>
        /// A game starts that is to be scaled with nothing chosen for it, and the profile it shares still holds another game's
        /// choice: what the player had there goes back first. Lossless Scaling is closed for it. Fails soft: the game is then
        /// scaled with what is there.
        /// </summary>
        private static async Task PutSharedBackAsync(IntPtr window)
        {
            try
            {
                if (SharedToPutBack(window) == null) return;
                int running = RunningProcess(out _);
                if (running != 0 && !await CloseAsync(running)) return;
                _settings = null; // closing it may have saved changes made in its window
                if (SharedToPutBack(window) is not { } own) return;
                var bytes = ReadShared(SettingsPath);
                var (text, bom, encoding) = Decode(bytes);
                if (LosslessScalingRules.WithSharedValues(text, own) is not { } back) return;
                WriteSettings(SettingsPath, bytes, bom, encoding.GetBytes(back));
                _applied = null;
                // The version this brings back isn't one the player chose just now.
                var seen = LosslessScalingRules.LsfgIn(back, null, null);
                lock (LsfgGate) if (KeptLsfg(seen.Profile) is { } kept) KeepLsfg(seen.Profile!, kept with { Seen = seen.Version });
                SettingsStore.Data.LosslessShared = new(own, LosslessScalingRules.SharedValues(back));
                SettingsStore.Save();
                DebugLogger.Log($"[Lossless] auto: the shared profile is as the player had it again ({own})");
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] putting the shared profile back failed: {ex.Message}"); }
        }

        // ── Scaling a game as it starts ─────────────────────────────────

        private static DispatcherQueueTimer? _watch;
        private static Func<bool>? _menuOpen;
        private static IntPtr _front;
        private static DateTime _frontSince;
        private static Game? _frontGame;
        private static int _frontPid;
        private static bool _frontLauncher;

        public static bool ScalesOnStart(Game game) => SettingsStore.Data.LosslessScalingGames.Contains(game.Key);

        public static void SetScalesOnStart(Game game, bool on)
        {
            var list = SettingsStore.Data.LosslessScalingGames;
            if (on == list.Contains(game.Key)) return;
            if (on) list.Add(game.Key); else list.Remove(game.Key);
            SettingsStore.Save();
            DebugLogger.Log($"[Lossless] scale {game.Name} when it starts: {(on ? "on" : "off")}");
        }

        /// <summary>
        /// Look for Lossless Scaling, and watch for games set to "Scale when this game starts": once such a game's window has
        /// been in front for <see cref="LosslessScalingRules.SettleTime"/> (without the in-game menu over it), press the
        /// shortcut once for that session. A resumed Quick Resume game is the same session, so it isn't pressed again.
        /// </summary>
        public static void Start(DispatcherQueue dispatcher, Func<bool> menuOpen)
        {
            Refresh(force: true);
            if (_watch != null) return;
            _menuOpen = menuOpen;
            ForegroundMonitor.Changed += Watch;
            _watch = dispatcher.CreateTimer();
            _watch.Interval = TimeSpan.FromSeconds(2);
            _watch.Tick += (_, _) => Watch();
            _watch.Start();
        }

        private static void Watch()
        {
            try
            {
                if (SettingsStore.Data.LosslessScalingGames.Count == 0) { _front = IntPtr.Zero; return; }
                Refresh();
                if (!Installed) return;
                var hwnd = LaunchMonitor.Foreground;
                var now = DateTime.UtcNow;
                if (_menuOpen?.Invoke() == true) { _frontSince = now; return; } // the menu sits over the game: start counting again after
                if (hwnd != _front)
                {
                    _front = hwnd;
                    _frontSince = now;
                    _frontGame = null;
                    _frontPid = WindowProcess(hwnd);
                    _frontLauncher = LosslessScalingRules.LooksLikeLauncher(ProcessPath(_frontPid));
                }
                // Looked up until found: the game may join the library after its window shows.
                _frontGame ??= PowerService.GameForForegroundProcess(_frontPid);
                if (_frontGame is not { } game || !ScalesOnStart(game)) return;
                string session = LosslessScalingRules.SessionKey(game.Key, _frontPid);
                if (Handled(session) || now - _frontSince < LosslessScalingRules.SettleTime) return;
                if (!GetWindowRect(hwnd, out var r) || DisplayOf(hwnd) is not { } display) return;
                var box = new ScreenBox(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                if (!LosslessScalingRules.AutoScaleDue(true, false, now - _frontSince, IsIconic(hwnd), LosslessScalingRules.BigEnough(box, display), _frontLauncher)) return;
                Record(session, LosslessOutcome.None); // handled from here on, whatever happens next
                int frameGen = ChosenFrameGen(game);
                DebugLogger.Log($"[Lossless] auto: {game.Name} has been in front {LosslessScalingRules.SettleTime.TotalSeconds:0} s ({box}){(frameGen > 0 ? $"; frame generation {Describe(frameGen)}" : "")}");
                // With frame generation chosen for the game, its settings are made to hold it first (that restarts Lossless
                // Scaling). Not over a profile of the game's own, nor over frame generation Scarlett doesn't know: those are
                // used as the player set them.
                var atStart = LosslessScalingRules.AtStart(ReadSettings().Text, ProcessPath(_frontPid), WindowTitle(hwnd), frameGen, Lsfg(hwnd));
                if (frameGen > 0 && atStart == LosslessAtStart.LeaveAlone) DebugLogger.Log($"[Lossless] auto: the profile Lossless Scaling uses for {game.Name} is left as it is");
                if (atStart != LosslessAtStart.LeaveAlone) Switch(game, hwnd, frameGen, null, auto: true, TimeSpan.Zero);
                else Ask(game, hwnd, auto: true, TimeSpan.Zero);
            }
            catch (Exception ex) { DebugLogger.Log($"[Lossless] watch failed: {ex.Message}"); }
        }

        // ── Win32 ───────────────────────────────────────────────────────

        private static bool IsAlive(IntPtr hwnd) => hwnd != IntPtr.Zero && LaunchMonitor.IsAlive(hwnd);

        private static int WindowProcess(IntPtr hwnd) => DesktopControlsService.WindowProcessId(hwnd);

        /// <summary>Where a process's program is (readable for elevated ones too), or null.</summary>
        private static string? ProcessPath(int pid)
        {
            if (pid <= 4) return null;
            var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref len) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>A process's top-level windows (shown or not) with their bounds; for a minimized one, those it is restored to. Those that belong to another only if asked (owned).</summary>
        private static List<(IntPtr Hwnd, bool Visible, ScreenBox Box)> TopWindows(int pid, bool owned = false)
        {
            var list = new List<(IntPtr Hwnd, bool Visible, ScreenBox Box)>();
            if (pid == 0) return list;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint owner);
                if (owner != pid || !owned && GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
                var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
                RECT r;
                if (IsIconic(h) && GetWindowPlacement(h, ref placement)) r = placement.normalPosition;
                else if (!GetWindowRect(h, out r)) return true;
                list.Add((h, IsWindowVisible(h), new ScreenBox(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        private static bool IsTopmost(IntPtr hwnd) => (GetWindowLong(hwnd, -20 /* GWL_EXSTYLE */) & 0x8 /* WS_EX_TOPMOST */) != 0;

        /// <summary>A window's title (Lossless Scaling profiles can name a game by it), or null.</summary>
        private static string? WindowTitle(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            var sb = new StringBuilder(512);
            return GetWindowText(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : null;
        }

        /// <summary>The bounds of the display a window is on.</summary>
        private static ScreenBox? DisplayOf(IntPtr hwnd)
        {
            var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return null;
            var m = info.rcMonitor;
            return new ScreenBox(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top);
        }

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int length, flags, showCmd, minX, minY, maxX, maxY; public RECT normalPosition; }

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT placement);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    }
}
