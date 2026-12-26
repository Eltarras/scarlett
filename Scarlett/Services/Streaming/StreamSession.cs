using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The stream that is open: Scarlett's own Edge window (<see cref="XboxPlayerWindow"/>), told from the player's browser by
    /// the profile it runs on, never by its program. It isn't a library game: nothing freezes it, counts its time or takes
    /// it for the game that is running, but Quick access names and closes it, and what waits for the player to stop playing
    /// waits for it too (<see cref="Open"/>).
    /// </summary>
    internal static class StreamSession
    {
        private const string KeyPrefix = "stream:";
        private const string EdgeProcess = "msedge";

        /// <summary>The stream and its window, replaced as one: other threads read it.</summary>
        private sealed record Session(Game Game, IntPtr Window, uint Pid)
        {
            /// <summary>The window is there and still Edge's: Windows gives a closed window's handle to another in time.</summary>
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

        // ── Whose Edge ──────────────────────────────────────────────────

        /// <summary>Whether a process is the stream's Edge: Edge, on Scarlett's own profile. Any thread; at once for any other program.</summary>
        public static bool Owns(int pid, string? path) =>
            path != null && Path.GetFileNameWithoutExtension(path.AsSpan()).Equals(EdgeProcess, StringComparison.OrdinalIgnoreCase)
            && StreamRoutes.On && XboxWebPlayer.UsesProfile(CommandLine(pid), XboxPlayerWindow.ProfileDir);

        /// <summary>The stream a process belongs to, also one left open by a Scarlett that has closed since; null for any other process.</summary>
        public static Game? Of(int pid)
        {
            if (!StreamRoutes.On || pid <= 4) return null;
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!process.ProcessName.Equals(EdgeProcess, StringComparison.OrdinalIgnoreCase)) return null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; } // gone
            if (!XboxWebPlayer.UsesProfile(CommandLine(pid), XboxPlayerWindow.ProfileDir)) return null;
            return Current ?? Described(KeyPrefix, L10n.Get("Streaming"));
        }

        /// <summary>The stream's own processes: Edge's on Scarlett's profile, never the player's browser. Not for the UI thread in a loop.</summary>
        public static List<int> ProcessIds()
        {
            var ids = new List<int>();
            foreach (var process in Process.GetProcessesByName(EdgeProcess))
                using (process)
                    if (XboxWebPlayer.UsesProfile(CommandLine(process.Id), XboxPlayerWindow.ProfileDir)) ids.Add(process.Id);
            return ids;
        }

        /// <summary>The stream's window, or zero while there's none. Off the UI thread.</summary>
        public static IntPtr FindWindow()
        {
            var pids = ProcessIds();
            return pids.Count == 0 ? IntPtr.Zero : GameSession.MainWindow(pids.ToHashSet());
        }

        // ── Watching and closing ────────────────────────────────────────

        /// <summary>
        /// Whether the stream is still open, and whose window is in front. A window that is gone is looked for once more: Edge
        /// may have replaced it. Off the UI thread.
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
                Interlocked.CompareExchange(ref _session, open ? SessionFor(last.Game, window) : null, last);
            }
            return (open, Front(menuOverGame));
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
        /// Closes the stream: asks its window to close and, when Edge is still there after a moment (a page may ask first),
        /// ends its processes. Only Scarlett's own Edge.
        /// </summary>
        public static Task CloseAsync() => Task.Run(async () =>
        {
            // One at a time: a stream opened after this waits for it, so its window is never taken for the old one's.
            await Closing.WaitAsync();
            try
            {
                var pids = ProcessIds();
                _session = null;
                if (pids.Count == 0) return;
                bool asked = GameSession.RequestClose(pids.ToHashSet()) > 0;
                for (int i = 0; i < 12 && asked && pids.Count > 0; i++)
                {
                    await Task.Delay(250);
                    pids = ProcessIds();
                }
                foreach (var pid in ProcessIds())
                {
                    try { using var process = Process.GetProcessById(pid); process.Kill(); }
                    catch (ArgumentException) { } // gone already
                    catch (Exception ex) { DebugLogger.Log($"[Stream] couldn't end Edge's process {pid}: {ex.Message}"); }
                }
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

        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, IntPtr information, int length, out int returned);
    }
}
