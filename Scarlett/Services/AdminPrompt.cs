using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// Windows' administrator prompt during one launch: finds it and brings it forward (<see cref="AdminPromptWatch"/> says
    /// when). It is Windows' own window, drawn by consent.exe as the system: Scarlett can neither read nor answer it.
    /// </summary>
    internal sealed class AdminPrompt
    {
        private const string Process = "consent";

        private readonly AdminPromptWatch _watch = new();
        /// <summary>Prompts there before the launch: about something else.</summary>
        private readonly HashSet<uint> _before = new();
        private HashSet<uint> _running = new();
        private IntPtr _window;
        private DateTime? _since;
        private TimeSpan _waited;

        internal AdminPrompt()
        {
            foreach (var (pid, _, name) in LaunchMonitor.RunningProcesses())
            {
                _running.Add(pid);
                if (Is(name)) _before.Add(pid);
            }
        }

        /// <summary>Windows waits for the player's answer.</summary>
        internal bool Waiting => _watch.Waiting;

        /// <summary>How long the launch has waited for the player's answers: no fault of the game's.</summary>
        internal TimeSpan Waited => _waited + (DateTime.UtcNow - _since ?? TimeSpan.Zero);

        /// <summary>The player said No, or the prompt ran out: nothing started after it.</summary>
        internal bool NotAllowed => _watch.NotAllowed(DateTime.UtcNow);

        /// <summary>What the loading screen's card says while Windows asks.</summary>
        internal static LaunchPrompt Card => new(IntPtr.Zero, "Windows", "", L10n.Get("WindowsAsksForPermissionText"), new List<PromptButton>(),
            Alert: true, Heading: L10n.Get("WindowsAsksForPermission")) { Permission = true };

        internal void Look() => Look(LaunchMonitor.RunningProcesses());

        internal void Look(List<(uint Pid, uint Parent, string Name)> processes)
        {
            var now = DateTime.UtcNow;
            var prompts = processes.Where(p => Is(p.Name) && !_before.Contains(p.Pid)).Select(p => p.Pid).ToHashSet();
            bool started = processes.Any(p => !_running.Contains(p.Pid) && AdminPromptWatch.Counts(p.Name));
            _running = processes.Select(p => p.Pid).ToHashSet();
            bool was = _watch.Waiting;
            _watch.Look(now, prompts.Count > 0, started);
            _window = prompts.Count > 0 ? WindowOf(prompts) : IntPtr.Zero;
            if (_watch.Waiting && !was)
            {
                _since = now;
                DebugLogger.Log("[Launch] Windows asks for administrator permission");
            }
            else if (was && !_watch.Waiting)
            {
                _waited += now - _since ?? TimeSpan.Zero;
                _since = null;
                DebugLogger.Log("[Launch] Windows' administrator prompt is gone");
            }
        }

        /// <summary>Bring the prompt to the front if Windows left it in the background, when it is time (<see cref="AdminPromptWatch.BringForward"/>).</summary>
        internal void BringForwardIfParked()
        {
            if (_watch.BringForward(DateTime.UtcNow, Parked)) BringForward();
        }

        /// <summary>Bring the prompt to the front (the player asks for it, or it is parked). Windows then shows it as it would by itself.</summary>
        internal void BringForward()
        {
            if (!Parked) return;
            // Scarlett is in front, so it may hand the front on. A controller's press doesn't count as the player's input
            // there; a harmless Alt tap does (as in App.TakeForeground).
            bool front = SetForegroundWindow(_window) && GetForegroundWindow() == _window;
            if (!front)
            {
                keybd_event(0x12 /* VK_MENU */, 0, 0, UIntPtr.Zero);
                keybd_event(0x12 /* VK_MENU */, 0, 0x2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
                front = SetForegroundWindow(_window);
            }
            if (front) _watch.Shown();
            DebugLogger.Log($"[Launch] Windows' administrator prompt was in the background; bringing it to the front: {(front ? "done" : "refused")}");
        }

        /// <summary>Its window waits behind others on the player's own desktop (on Windows' secure one, nothing can be in front of it).</summary>
        private bool Parked => _window != IntPtr.Zero && GetForegroundWindow() != _window && OnPlayersDesktop();

        /// <summary>The screen shows this desktop. While Windows shows the prompt on its secure one, programs can't open that.</summary>
        private static bool OnPlayersDesktop()
        {
            var desktop = OpenInputDesktop(0, false, 0x1 /* DESKTOP_READOBJECTS */);
            if (desktop == IntPtr.Zero) return false;
            CloseDesktop(desktop);
            return true;
        }

        private static IntPtr WindowOf(HashSet<uint> prompts)
        {
            var found = IntPtr.Zero;
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (!prompts.Contains(pid)) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);

        private static bool Is(string process) => process.Equals(Process, StringComparison.OrdinalIgnoreCase);
    }
}
