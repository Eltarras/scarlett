using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>
    /// Windows' administrator prompt during one launch: finds it and brings it forward (<see cref="AdminPromptWatch"/> says
    /// when). It is Windows' own window, drawn by consent.exe as the system: Scarlett can neither read nor answer it.
    /// <para>
    /// What a prompt left in the background looks like depends on Windows' setting. Without the dimmed screen it is the prompt
    /// itself, open behind the other windows (seen in a Windows 11 VM, 30 December 2026: for a program in the background
    /// that names its own window, as launchers do; AllowSetForegroundWindow for it changed nothing). With the dimmed screen,
    /// the default, it is a minimised stand-in for the taskbar, of consent.exe or of the service that starts it, and going
    /// to it dims the screen and asks (from others' reports, not seen by us).
    /// </para>
    /// </summary>
    internal sealed class AdminPrompt
    {
        private const string Process = "consent", Service = "svchost";
        /// <summary>The start of the stand-in's window class.</summary>
        private const string StandInClass = "$$$Secure UAP";

        private readonly AdminPromptWatch _watch = new();
        /// <summary>Prompts there before the launch: about something else.</summary>
        private readonly HashSet<uint> _before = new();
        private readonly HashSet<IntPtr> _standInsBefore = new();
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
            Windows((hwnd, _) =>
            {
                if (IsStandIn(hwnd)) _standInsBefore.Add(hwnd);
                return true;
            });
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
            var services = processes.Where(p => p.Name.Equals(Service, StringComparison.OrdinalIgnoreCase)).Select(p => p.Pid).ToHashSet();
            _window = WindowOf(prompts, services);
            _watch.Look(now, prompts.Count > 0 || _window != IntPtr.Zero, started);
            // It has the screen: by itself, or since it was brought forward.
            if (_watch.Waiting && (!OnPlayersDesktop() || (_window != IntPtr.Zero && GetForegroundWindow() == _window))) _watch.Shown();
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
            // As from Alt+Tab, which also opens a minimised one: Windows doesn't let Scarlett restore a window of the system's.
            // Scarlett is in front, so it may hand the front on. A controller's press doesn't count as the player's input
            // there; a harmless Alt tap does (as in App.TakeForeground).
            keybd_event(0x12 /* VK_MENU */, 0, 0, UIntPtr.Zero);
            keybd_event(0x12 /* VK_MENU */, 0, 0x2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
            SwitchToThisWindow(_window, true);
            SetForegroundWindow(_window);
            DebugLogger.Log("[Launch] Windows' administrator prompt is in the background: bringing it to the front");
        }

        /// <summary>
        /// The prompt's own window while it is in front, else zero. Without the dimmed screen that is a normal window, which
        /// an always-on-top one covers even so (seen in the VM: it had the keyboard, under the loading screen).
        /// </summary>
        internal IntPtr InFront => _window != IntPtr.Zero && GetForegroundWindow() == _window ? _window : IntPtr.Zero;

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

        /// <summary>The prompt's window, or its stand-in: the one of the prompt itself if both are there.</summary>
        private IntPtr WindowOf(HashSet<uint> prompts, HashSet<uint> services)
        {
            IntPtr prompt = IntPtr.Zero, standIn = IntPtr.Zero;
            Windows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd, out uint pid);
                bool asks = prompts.Contains(pid);
                if (!asks && !services.Contains(pid)) return true;
                if (IsStandIn(hwnd)) { if (standIn == IntPtr.Zero && !_standInsBefore.Contains(hwnd)) standIn = hwnd; }
                else if (asks && prompt == IntPtr.Zero) prompt = hwnd;
                return true;
            });
            return prompt != IntPtr.Zero ? prompt : standIn;
        }

        private static bool IsStandIn(IntPtr hwnd)
        {
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, name.Capacity);
            return name.ToString().StartsWith(StandInClass, StringComparison.Ordinal);
        }

        private static void Windows(EnumWindowsProc look) => EnumWindows(look, IntPtr.Zero);

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern void SwitchToThisWindow(IntPtr hwnd, bool fromAltTab);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);

        private static bool Is(string process) => process.Equals(Process, StringComparison.OrdinalIgnoreCase);
    }
}
