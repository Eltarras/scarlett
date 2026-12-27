using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Battle.net on this PC: starts its games through it, opens its uninstaller, and says which titles are its games. Those
    /// are left out of Quick Resume, the frame limiter and Mouse controls: most are online games, where that can
    /// disconnect the player or look like cheating, and nothing in their folders tells.
    /// </summary>
    internal static class BattleNetClient
    {
        internal static string? Exe() => WindowsApps.LinkProgram("battlenet", "Battle.net.exe");

        /// <summary>A game waits for Battle.net to come up.</summary>
        internal static bool Waiting { get; private set; }

        /// <summary>
        /// Ask Battle.net for a game. When it doesn't run, or only just started, that waits until it is up, on a pool thread,
        /// and is dropped once <paramref name="wanted"/> says the player no longer waits for the game.
        /// </summary>
        internal static void Start(Game game, Func<bool> wanted)
        {
            string exe = File.Exists(game.LaunchTarget) ? game.LaunchTarget : Exe() ?? throw new InvalidOperationException(L10n.Format("Launcher0NotInstalled", "Battle.net"));
            string arguments = BattleNetInstalls.Arguments(game.SourceId);
            if (RunningFor() is { } age && age >= BattleNetStart.Patience)
            {
                Run(exe, arguments);
                return;
            }
            if (RunningFor() == null)
            {
                DebugLogger.Log($"[Library] {game.Key}: Battle.net isn't running; starting it first");
                Run(exe, "");
            }
            Waiting = true;
            _ = Task.Run(async () =>
            {
                try { await AskOnceUpAsync(game, exe, arguments, wanted); }
                catch (Exception ex) { DebugLogger.Log($"[Library] {game.Key}: Battle.net wasn't asked for it: {ex.Message}"); }
                finally { Waiting = false; }
            });
        }

        private static async Task AskOnceUpAsync(Game game, string exe, string arguments, Func<bool> wanted)
        {
            var start = new BattleNetStart();
            var clock = Stopwatch.StartNew();
            var before = RunningFor() ?? TimeSpan.Zero;
            while (true)
            {
                await Task.Delay(500);
                if (!wanted())
                {
                    DebugLogger.Log($"[Library] {game.Key}: no longer waited for, Battle.net isn't asked for it");
                    return;
                }
                var step = start.Look(before + clock.Elapsed, WidestWindow());
                if (step == BattleNetStep.Wait) continue;
                DebugLogger.Log($"[Library] {game.Key}: asking Battle.net for it after {clock.Elapsed.TotalSeconds:0} s{(step == BattleNetStep.SendAndWait ? ", though its main window isn't up" : "")}");
                Run(exe, arguments);
                if (step == BattleNetStep.Send) return;
            }
        }

        private static void Run(string exe, string arguments) =>
            Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();

        /// <summary>Opens Blizzard's own uninstaller for a game, or Battle.net where there is none.</summary>
        internal static void OpenUninstall(Game game)
        {
            var command = BattleNetInstalls.Uninstaller(WindowsApps.Read(), game.SourceId, game.InstallDir);
            if (command is { } own && File.Exists(own.Program))
            {
                Process.Start(new ProcessStartInfo(own.Program, own.Arguments ?? "") { UseShellExecute = true })?.Dispose();
                return;
            }
            DebugLogger.Log($"[Uninstall] {game.Key}: no uninstaller in Windows' installed apps; opening Battle.net");
            Run(Exe() ?? throw new InvalidOperationException(L10n.Format("Launcher0NotInstalled", "Battle.net")), "");
        }

        // ── Which titles are its games ──────────────────────────────────────

        /// <summary>
        /// Whether a title is one of its games: found by the library, or added by hand (also one the library doesn't know,
        /// which starts Battle.net itself). Only where Battle.net's games are listed at all.
        /// </summary>
        internal static bool Has(Game game)
        {
            if (game.Source == GameSource.BattleNet) return true;
            if (game.Source != GameSource.Manual || game.IsApp || !LauncherGames.Offered) return false;
            return LibraryService.LauncherOf(game) == GameSource.BattleNet || GameIdentity.Programs(game).Any(BattleNetInstalls.IsClient);
        }

        /// <summary>Where a game comes from as the anti-cheat rule asks for it: Battle.net also for its games added by hand.</summary>
        internal static GameSource SourceOf(Game game) => Has(game) ? GameSource.BattleNet : game.Source;

        // ── Windows ─────────────────────────────────────────────────────────

        private static List<Process> Processes() => Process.GetProcessesByName("Battle.net").ToList();

        /// <summary>How long Battle.net has been running, or null when it isn't.</summary>
        private static TimeSpan? RunningFor()
        {
            TimeSpan? longest = null;
            foreach (var process in Processes())
                using (process)
                {
                    var age = BattleNetStart.Patience; // when Windows won't say: as good as up
                    try { age = DateTime.Now - process.StartTime; }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    if (longest == null || age > longest) longest = age;
                }
            return longest;
        }

        /// <summary>The width of Battle.net's widest window, at 100% scaling, a minimized one by what it is restored to; 0 without one.</summary>
        private static int WidestWindow()
        {
            var ids = new HashSet<uint>();
            foreach (var process in Processes())
                using (process) ids.Add((uint)process.Id);
            int widest = 0;
            if (ids.Count == 0) return 0;
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                var place = new WINDOWPLACEMENT { Length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
                if (!ids.Contains(pid) || !GetWindowPlacement(hwnd, ref place)) return true;
                // The display's scaling, not the window's: one that doesn't scale itself is stretched by Windows, and says 100%.
                if (GetDpiForMonitor(MonitorFromWindow(hwnd, 2), 0, out uint dpi, out uint _) != 0 || dpi == 0) dpi = 96;
                widest = Math.Max(widest, (int)((place.Right - place.Left) * 96L / dpi));
                return true;
            }, IntPtr.Zero);
            return widest;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPLACEMENT
        {
            public uint Length, Flags, Show;
            public int MinX, MinY, MaxX, MaxY, Left, Top, Right, Bottom;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc each, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT place);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    }
}
