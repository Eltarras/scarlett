using Scarlett.Models;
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

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The stream that is open: Scarlett's own Edge window (<see cref="XboxPlayerWindow"/>), told from the player's browser by
    /// the profile it runs on, never by its program, or the Moonlight in Scarlett's own tools folder (<see cref="Moonlight"/>),
    /// told from one the player has by where it is, or an app of the player's own (<see cref="PlayStationRemote"/>, NVIDIA's with
    /// <see cref="GeForceNowPlayer"/>) from when its tile opened it until it closes. It isn't a library game: nothing freezes it, counts its time or takes
    /// it for the game that is running, but Quick access names and closes it, and what waits for the player to stop playing
    /// waits for it too (<see cref="Open"/>).
    /// </summary>
    internal static class StreamSession
    {
        private const string KeyPrefix = "stream:";
        private const string EdgeProcess = "msedge", MoonlightProcess = "Moonlight";

        /// <summary>The stream and its window, replaced as one: other threads read it.</summary>
        private sealed record Session(Game Game, IntPtr Window, uint Pid)
        {
            /// <summary>The window is there and still the stream's: Windows gives a closed window's handle to another in time.</summary>
            public bool Alive => GetWindowThreadProcessId(Window, out uint pid) != 0 && pid == Pid;
        }
        private static volatile Session? _session;

        /// <summary>A stream's window is open, in front or not.</summary>
        public static bool Open => _session is { Alive: true };

        /// <summary>The open stream as Quick access shows it; null with none.</summary>
        public static Game? Current => _session is { Alive: true } s ? s.Game : null;

        public static bool IsStream(Game game) => game.Key.StartsWith(KeyPrefix, StringComparison.Ordinal);

        /// <summary>A stream as a game Quick access can name and close: an app, so nothing suspends it or gives it a preset.</summary>
        public static Game GameFor(StreamRoute route, StreamTitle title, string name) => Described($"{KeyPrefix}{route.Id}:{title.Key}", name);

        private static Game Described(string key, string name) => new()
        {
            Key = key, Source = GameSource.Manual, SourceId = key, Name = name, IsApp = true, LaunchKind = LaunchKind.Exe, LaunchTarget = "",
        };

        /// <summary>The stream's window is up.</summary>
        public static void Opened(Game game, IntPtr window) => _session = SessionFor(game, window);

        private static Session SessionFor(Game game, IntPtr window)
        {
            GetWindowThreadProcessId(window, out uint pid);
            return new Session(game, window, pid);
        }

        /// <summary>Brings the open stream's window to the front when it is <paramref name="game"/>'s; false when it isn't open.</summary>
        public static bool ReturnTo(Game game)
        {
            if (_session is not { } s || s.Game.Key != game.Key || !s.Alive) return false;
            LaunchMonitor.BringToFront(s.Window);
            return true;
        }

        // ── The player's own app ────────────────────────────────────────

        /// <summary>
        /// The app the PlayStation's or GeForce NOW's tile opened: every process of its programs is the stream's until its window
        /// is gone. Before and after it is a program of the player's like any other.
        /// </summary>
        /// <param name="Own">The process Scarlett started; null when it was running already.</param>
        /// <param name="Lingers">Processes of it stay when its window is closed: it has closed once no window is left.</param>
        private sealed record PlayersApp(IReadOnlyList<string> Programs, Process? Own, bool Lingers)
        {
            public bool Is(string path) => Programs.Contains(path, StringComparer.OrdinalIgnoreCase);
        }
        private static volatile PlayersApp? _playersApp;

        /// <summary>The app is the stream's from here on: started for it, or open already (<paramref name="own"/> null).</summary>
        public static void Started(IReadOnlyList<string> programs, Process? own, bool lingers) => _playersApp = new(programs, own, lingers);

        private static bool IsPlayersApp(string? path) => path != null && _playersApp is { } app && app.Is(path);

        /// <summary>The processes of an app's programs, by their full paths. Off the UI thread.</summary>
        public static List<int> ProcessIdsOf(IReadOnlyList<string> programs)
        {
            var ids = new List<int>();
            foreach (var program in programs)
                foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program)))
                    using (process)
                        if (!Ended(process) && string.Equals(ProgramPath(process.Id), program, StringComparison.OrdinalIgnoreCase)) ids.Add(process.Id);
            return ids;
        }

        /// <summary>
        /// Asks the app to close, more than once: chiaki-ng ends its stream at the first and itself at the next. It may ask the
        /// player something first (whether the console should sleep), so it isn't ended here for not closing: it then stays
        /// open as the player's own. Only one Scarlett started that has no window yet is ended, so that nothing opens later.
        /// For Scarlett's own closing (another stream, or back while it opens); the menu's Close ends it once confirmed, as any app.
        /// </summary>
        private static async Task CloseAsync(PlayersApp app)
        {
            var ids = ProcessIdsOf(app.Programs);
            bool asked = false;
            for (int i = 0; i < 24 && ids.Count > 0; i++)
            {
                if (i % 8 == 0) asked |= GameSession.RequestClose(ids.ToHashSet()) > 0;
                await Task.Delay(250);
                ids = ProcessIdsOf(app.Programs);
                if (asked && app.Lingers && GameSession.MainWindow(ids.ToHashSet()) == IntPtr.Zero) ids.Clear(); // what stays has no window
            }
            if (ids.Count > 0 && !asked && app.Own is { } own)
            {
                try { own.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // gone already
                ids.Remove(own.Id);
            }
            LetGo(app);
            DebugLogger.Log($"[Stream] the player's app {(ids.Count == 0 ? "closed" : "was asked to close and is still open")}");
        }

        private static void LetGo(PlayersApp app)
        {
            if (Interlocked.CompareExchange(ref _playersApp, null, app) == app) app.Own?.Dispose();
        }

        // ── Whose Edge, whose Moonlight ─────────────────────────────────

        /// <summary>
        /// Whether a process is the stream's: Edge on a profile of Scarlett's own, Scarlett's own Moonlight, or the player's app
        /// that a tile opened. Any thread; at once for any other program.
        /// </summary>
        public static bool Owns(int pid, string? path)
        {
            if (path == null) return false;
            if (IsPlayersApp(path)) return true;
            var name = Path.GetFileNameWithoutExtension(path.AsSpan());
            if (name.Equals(EdgeProcess, StringComparison.OrdinalIgnoreCase)) return OwnEdge(pid);
            return name.Equals(MoonlightProcess, StringComparison.OrdinalIgnoreCase) && PcHostStreams.On && OwnMoonlight(pid, path);
        }

        /// <summary>Xbox's web player or GeForce NOW's website: both are only ever open as the stream.</summary>
        private static bool OwnEdge(int pid) => CommandLine(pid) is { } line
            && (XboxWebPlayer.UsesProfile(line, XboxPlayerWindow.ProfileDir) || XboxWebPlayer.UsesProfile(line, GeForceNowPlayer.ProfileDir));

        /// <summary>
        /// The Moonlight started for a stream, held so that its ID stays its own, or any other from Scarlett's tools folder
        /// (one left by a Scarlett that has closed since). A Moonlight the player installed is somewhere else.
        /// </summary>
        private static bool OwnMoonlight(int pid, string? path) =>
            (_moonlight is { } started && started.Id == pid) || string.Equals(path, Moonlight.Tool.Exe, StringComparison.OrdinalIgnoreCase);
        private static volatile Process? _moonlight;

        /// <summary>Moonlight was started for the stream being opened.</summary>
        public static void Started(Process moonlight) => _moonlight = moonlight;

        /// <summary>The stream a process belongs to, also one left open by a Scarlett that has closed since; null for any other process.</summary>
        public static Game? Of(int pid)
        {
            if (pid <= 4) return null;
            try
            {
                using var process = Process.GetProcessById(pid);
                string name = process.ProcessName;
                bool playersApp = _playersApp is { } app && app.Programs.Any(p => name.Equals(Path.GetFileNameWithoutExtension(p), StringComparison.OrdinalIgnoreCase))
                    && IsPlayersApp(ProgramPath(pid));
                if (!playersApp && (name.Equals(EdgeProcess, StringComparison.OrdinalIgnoreCase) ? !OwnEdge(pid)
                    : !name.Equals(MoonlightProcess, StringComparison.OrdinalIgnoreCase) || !OwnMoonlight(pid, ProgramPath(pid)))) return null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; } // gone
            return Current ?? Described(KeyPrefix, L10n.Get("Streaming"));
        }

        /// <summary>The stream's processes: Scarlett's own (<see cref="OwnIds"/>), or the player's app's while it is the stream. Not for the UI thread in a loop.</summary>
        public static List<int> ProcessIds()
        {
            var ids = OwnIds();
            if (_playersApp is { } app) ids.AddRange(ProcessIdsOf(app.Programs));
            return ids;
        }

        /// <summary>Edge's on Scarlett's profiles and Scarlett's Moonlight, never the player's.</summary>
        private static List<int> OwnIds()
        {
            var ids = new List<int>();
            foreach (var process in Process.GetProcessesByName(EdgeProcess))
                using (process)
                    if (OwnEdge(process.Id)) ids.Add(process.Id);
            foreach (var process in Process.GetProcessesByName(MoonlightProcess))
                using (process)
                {
                    if (Ended(process)) continue;
                    if (OwnMoonlight(process.Id, ProgramPath(process.Id))) ids.Add(process.Id);
                }
            return ids;
        }

        /// <summary>It has ended, though Windows still lists it: nothing more can be asked of it, so nothing waits for it.</summary>
        private static bool Ended(Process process)
        {
            try { return process.HasExited; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
        }

        /// <summary>The stream's window, or zero while there's none. Off the UI thread.</summary>
        public static IntPtr FindWindow()
        {
            var pids = ProcessIds();
            return pids.Count == 0 ? IntPtr.Zero : GameSession.MainWindow(pids.ToHashSet());
        }

        /// <summary>
        /// The window with the picture of a Moonlight just started, or zero while there's none: Moonlight first shows how it
        /// connects, or what went wrong, in a window of its own (Qt's), and then plays in another. Off the UI thread.
        /// </summary>
        public static IntPtr PictureWindow(Process moonlight)
        {
            var window = IntPtr.Zero;
            var name = new StringBuilder(64);
            EnumWindows((hwnd, _) =>
            {
                if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != moonlight.Id || !IsWindowVisible(hwnd)) return true;
                if (GetClassName(hwnd, name.Clear(), name.Capacity) == 0 || name.ToString().StartsWith("Qt", StringComparison.Ordinal)) return true;
                if (!GetWindowRect(hwnd, out var at) || at.Right - at.Left < 640 || at.Bottom - at.Top < 360) return true;
                window = hwnd;
                return false;
            }, IntPtr.Zero);
            return window;
        }

        // ── Watching and closing ────────────────────────────────────────

        /// <summary>
        /// Whether the stream is still open, and whose window is in front. A window that is gone is looked for once more: Edge
        /// may have replaced it, and Moonlight may say in another why the stream ended. Off the UI thread.
        /// </summary>
        public static (bool Open, TitleFront Front) Look(bool menuOverGame)
        {
            var last = _session;
            bool open = last is { Alive: true };
            if (!open && last != null)
            {
                var window = FindWindow();
                open = window != IntPtr.Zero;
                // Only the stream looked at: another may have been opened meanwhile.
                if (Interlocked.CompareExchange(ref _session, open ? SessionFor(last.Game, window) : null, last) == last && !open) _ = LetGoAsync();
            }
            var front = Front(menuOverGame);
            // NVIDIA's app may show a game in a window of its second program: the one played in is the one to come back to.
            if (front == TitleFront.Title && _playersApp is { Programs.Count: > 1 } && _session is { } now
                && LaunchMonitor.Foreground is var shown && shown != now.Window && SessionFor(now.Game, shown) is var played && IsPlayersApp(ProgramPath((int)played.Pid)))
                Interlocked.CompareExchange(ref _session, played, now);
            return (open, front);
        }

        /// <summary>The player closed the stream: its Moonlight has ended, or is about to, and is not left behind (<see cref="ToolProcess"/>).</summary>
        private static async Task LetGoAsync()
        {
            if (_playersApp is { } app) LetGo(app);
            if (Interlocked.Exchange(ref _moonlight, null) is { } moonlight) await Task.Run(() => Moonlight.EndAsync(moonlight));
        }

        private static TitleFront Front(bool menuOverGame)
        {
            var front = LaunchMonitor.Foreground;
            if (front == IntPtr.Zero) return TitleFront.Unclear;
            if (front == App.MainHwnd) return menuOverGame ? TitleFront.Unclear : TitleFront.Scarlett;
            int pid = GameSession.ForegroundProcessId;
            if (pid == Environment.ProcessId || PowerService.GameOrAppForForegroundProcess(pid) is not { } entry) return TitleFront.Unclear;
            return IsStream(entry) ? TitleFront.Title : entry.IsApp ? TitleFront.OtherApp : TitleFront.OtherGame;
        }

        /// <summary>
        /// Closes the stream: asks its window to close and, when it is still there after a moment (a page may ask first; Moonlight
        /// tells the PC), ends its processes. Only Scarlett's own Edge and Moonlight: a tile's app is the player's and only asked.
        /// </summary>
        public static Task CloseAsync() => Task.Run(async () =>
        {
            // One at a time: a stream opened after this waits for it, so its window is never taken for the old one's.
            await Closing.WaitAsync();
            try
            {
                _session = null;
                if (_playersApp is { } app) await CloseAsync(app);
                var pids = OwnIds();
                if (pids.Count == 0) { await LetGoAsync(); return; }
                bool asked = GameSession.RequestClose(pids.ToHashSet()) > 0;
                int waits = _moonlight == null ? 12 : 24;
                for (int i = 0; i < waits && asked && pids.Count > 0; i++)
                {
                    await Task.Delay(250);
                    pids = OwnIds();
                }
                foreach (var pid in OwnIds())
                {
                    try { using var process = Process.GetProcessById(pid); process.Kill(); }
                    catch (ArgumentException) { } // gone already
                    catch (Exception ex) { DebugLogger.Log($"[Stream] couldn't end process {pid}: {ex.Message}"); }
                }
                await LetGoAsync();
                DebugLogger.Log("[Stream] closed the player window");
            }
            catch (Exception ex) { DebugLogger.Log($"[Stream] closing the player window: {ex.GetType().Name} {ex.Message}"); }
            finally { Closing.Release(); }
        });
        private static readonly SemaphoreSlim Closing = new(1, 1);

        // ── A process's command line ────────────────────────────────────

        /// <summary>A process's command line, as Windows keeps it; null when it can't be read or the process is gone.</summary>
        private static string? CommandLine(int pid)
        {
            var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (process == IntPtr.Zero) return null;
            var buffer = IntPtr.Zero;
            try
            {
                const int processCommandLineInformation = 60;
                NtQueryInformationProcess(process, processCommandLineInformation, IntPtr.Zero, 0, out int size);
                if (size <= 0) return null;
                buffer = Marshal.AllocHGlobal(size);
                if (NtQueryInformationProcess(process, processCommandLineInformation, buffer, size, out _) < 0) return null;
                // A UNICODE_STRING: its length in bytes, then a pointer to the text, which follows in the same buffer.
                int length = (ushort)Marshal.ReadInt16(buffer);
                var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, length / 2);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
                CloseHandle(process);
            }
        }

        /// <summary>The program a process runs; null when it can't be read or the process is gone.</summary>
        private static string? ProgramPath(int pid)
        {
            var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
        private delegate bool WindowVisitor(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visit, IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, IntPtr information, int length, out int returned);
    }
}
