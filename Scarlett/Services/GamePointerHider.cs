using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Hides the mouse pointer over a game and brings it back (<see cref="GamePointerRules"/> says when, <see cref="GamePointer"/>
    /// over what). With the call Windows has for its Magnifier: nothing is done to the game, which gets the same mouse
    /// movement and clicks and is told its pointer shows. PointerHider's ways don't reach a game: a ShowCursor count belongs
    /// to one program's windows, and a pointer parked in a corner still shows a few pixels and is where the game scrolls.
    /// Windows keeps the hiding for this process only and ends it with the process, however that ends. Shown again, by this
    /// or by the process ending, the pointer is drawn from its next movement on (tried in a VM, Windows 11 build 26300). A process that is frozen keeps it hidden, so all of this
    /// runs on a thread of its own, which a hanging screen of Scarlett's doesn't stop.
    /// Movement is heard through Windows' notices about the pointer (SetWinEventHook, outside the game), only while it is
    /// hidden. Not through Raw Input: that hands the mouse to one window per process, and Enhanced trackpad may have it.
    /// The thread sleeps until the controller is used over a game that may have its pointer hidden.
    /// </summary>
    internal static class GamePointerHider
    {
        /// <summary>A game's window in front, and the rules for this run of the game.</summary>
        internal sealed record Target(IntPtr Window, string Name, GamePointerRules Rules);

        private const uint EventForeground = 0x0003, EventDesktopSwitch = 0x0020, EventLocationChange = 0x800B;
        private const int ObjectCursor = -9;
        private const uint CursorShowing = 0x1, AllInput = 0x04FF, InputAvailable = 0x0004, WaitFailed = 0xFFFFFFFF;
        /// <summary>Notices of gyro movement come hundreds of times a second: heard together this often.</summary>
        private const int GyroPauseMs = 50;
        /// <summary>Lines about one window; after that the log has seen how it goes there.</summary>
        private const int MaxLines = 20;
        private static readonly int CursorInfoSize = Marshal.SizeOf<CursorInfo>();

        private static readonly AutoResetEvent Changed = new(false), Used = new(false);
        private static readonly WinEventProc OnEvent = Heard; // kept: Windows calls it for as long as a hook is there
        private static Thread? _thread;
        private static volatile Target? _target;
        private static volatile bool _stopped;
        private static long _gyroAt = long.MinValue;

        // The thread's own.
        private static bool _moved, _away, _ready;
        private static IntPtr _foregroundHook, _desktopHook, _cursorHook;
        private static int _lines;
        private static long _lookAt;

        /// <summary>Hide over this window while the controller is used; null: nowhere, and a hidden pointer comes back. UI thread.</summary>
        internal static void Set(Target? target)
        {
            if (_stopped || (_target?.Window == target?.Window && ReferenceEquals(_target?.Rules, target?.Rules))) return;
            _target = target;
            if (_thread == null)
            {
                if (target == null) return;
                _thread = new Thread(Run) { IsBackground = true, Name = "Scarlett pointer in games" };
                _thread.Start();
            }
            Changed.Set();
        }

        /// <summary>The controller is in use. Any thread, at every report.</summary>
        internal static void ControllerUsed()
        {
            if (_target is { Rules: { Hidden: false } }) Used.Set();
        }

        /// <summary>Gyro aiming moved the pointer. Any thread, up to 500 times a second.</summary>
        internal static void GyroMoved() => Volatile.Write(ref _gyroAt, Environment.TickCount64);

        /// <summary>Scarlett is closing: the pointer is back before it goes. UI thread.</summary>
        internal static void Stop()
        {
            _stopped = true;
            _target = null;
            Changed.Set();
            if (_thread?.Join(500) == false) DebugLogger.Log("[Pointer] games: the thread didn't stop in time; Windows shows the pointer once Scarlett has closed");
            _thread = null;
        }

        private static void Run()
        {
            Target? target = null;
            var idle = new WaitHandle[] { Changed, Used };
            while (!_stopped)
            {
                try
                {
                    if (!ReferenceEquals(target, _target))
                    {
                        if (target != null) Show(target, _target == null ? "it is left alone from now on" : "another game is in front");
                        target = _target;
                        _lines = 0;
                    }
                    if (target == null)
                    {
                        Changed.WaitOne();
                        continue;
                    }
                    if (target.Rules.Hidden)
                    {
                        WaitHidden(target);
                        continue;
                    }
                    if (WaitHandle.WaitAny(idle) == 0) continue;
                    if (GetForegroundWindow() == target.Window && Look() is { } look && target.Rules.ControllerUsed(look, Environment.TickCount64)) Hide(target);
                    else if (target.Rules.LeftAlone && _lines < MaxLines)
                    {
                        _lines = MaxLines;
                        DebugLogger.Log($"[Pointer] left alone in {target.Name}: the game moves it itself");
                    }
                    // A held stick reports hundreds of times a second.
                    if (!target.Rules.Hidden) Changed.WaitOneKeeping(GamePointerRules.LookEveryMs);
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Pointer] games: {ex.Message}; the pointer isn't hidden there any more");
                    break;
                }
            }
            try { if (target != null) Show(target, _stopped ? "Scarlett closes" : "an error"); if (_ready) MagUninitialize(); }
            catch (Exception ex) { DebugLogger.Log($"[Pointer] games: {ex.Message}"); }
        }

        private static void WaitHidden(Target target)
        {
            var handles = new[] { Changed.SafeWaitHandle.DangerousGetHandle() };
            long wait = _lookAt - Environment.TickCount64;
            uint woke = MsgWaitForMultipleObjectsEx(1, handles, (uint)Math.Clamp(wait, 0, GamePointerRules.HiddenLookMs), AllInput, InputAvailable);
            if (woke == 0) return; // another window, or none: the loop sees to it
            if (woke == WaitFailed) throw new InvalidOperationException($"waiting failed ({Marshal.GetLastWin32Error()})");
            _moved = _away = false;
            while (PeekMessage(out var message, IntPtr.Zero, 0, 0, 1)) DispatchMessage(ref message);
            if (_away || GetForegroundWindow() != target.Window) { Show(target, "the game isn't in front any more"); return; }
            // Looked at now and then all the same: the notice of one small movement can take Windows a second or more, and
            // the notices about every other window's place keep coming in between.
            long now = Environment.TickCount64;
            if (!_moved && now < _lookAt) return;
            _lookAt = now + GamePointerRules.HiddenLookMs;
            if (Look() is not { } look) return;
            if (target.Rules.Moved(look, now, _moved)) Shown(target, $"it moved, {(look.InputAge <= GamePointerRules.InputMs ? "by hand" : "by the game")}");
            else if (look.GyroAge < GamePointerRules.GyroMs) Changed.WaitOneKeeping(GyroPauseMs);
        }

        /// <summary>Waits, but leaves the news for whoever waits next.</summary>
        private static void WaitOneKeeping(this AutoResetEvent change, int milliseconds)
        {
            if (change.WaitOne(milliseconds)) change.Set();
        }

        private static void Hide(Target target)
        {
            _ready = _ready || MagInitialize();
            // Before it is hidden, so that no movement goes unheard.
            _cursorHook = SetWinEventHook(EventLocationChange, EventLocationChange, IntPtr.Zero, OnEvent, 0, 0, 0);
            _foregroundHook = SetWinEventHook(EventForeground, EventForeground, IntPtr.Zero, OnEvent, 0, 0, 0);
            _desktopHook = SetWinEventHook(EventDesktopSwitch, EventDesktopSwitch, IntPtr.Zero, OnEvent, 0, 0, 0);
            if (_cursorHook == IntPtr.Zero || _foregroundHook == IntPtr.Zero || _desktopHook == IntPtr.Zero || !MagShowSystemCursor(false))
                throw new InvalidOperationException($"Windows didn't hide it ({Marshal.GetLastWin32Error()})");
            _lookAt = Environment.TickCount64 + GamePointerRules.HiddenLookMs;
            Line($"hidden in {target.Name}: the controller is used");
        }

        private static void Show(Target target, string why)
        {
            bool hidden = target.Rules.Show();
            if (hidden || _cursorHook != IntPtr.Zero) Shown(target, why);
        }

        private static void Shown(Target target, string why)
        {
            MagShowSystemCursor(true);
            foreach (var hook in new[] { _cursorHook, _foregroundHook, _desktopHook })
                if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            _cursorHook = _foregroundHook = _desktopHook = IntPtr.Zero;
            Line($"shown in {target.Name}: {why}");
        }

        private static void Line(string text)
        {
            if (_lines >= MaxLines) return;
            _lines++;
            DebugLogger.Log("[Pointer] " + text);
        }

        private static void Heard(IntPtr hook, uint what, IntPtr window, int id, int child, uint thread, uint time)
        {
            if (what == EventLocationChange) _moved |= id == ObjectCursor;
            else _away |= what == EventDesktopSwitch; // the window in front is looked at after every notice
        }

        private static PointerLook? Look()
        {
            var cursor = new CursorInfo { Size = CursorInfoSize };
            var input = new LastInputInfo { Size = 8 };
            if (!GetCursorInfo(ref cursor)) return null; // Windows' own approval and lock screens
            long now = Environment.TickCount64, gyro = Volatile.Read(ref _gyroAt);
            // Windows' 32-bit clock wraps after 49 days: only the difference counts.
            long age = GetLastInputInfo(ref input) ? unchecked((uint)now - input.Tick) : 0;
            // A tick newer than the clock just read.
            if (age > uint.MaxValue - 60_000) age = 0;
            return new PointerLook(cursor.Flags == CursorShowing, cursor.X, cursor.Y, age, gyro == long.MinValue ? long.MaxValue : now - gyro);
        }

        private delegate void WinEventProc(IntPtr hook, uint what, IntPtr window, int id, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size; public uint Flags; public IntPtr Cursor; public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint Size, Tick; }
        [StructLayout(LayoutKind.Sequential)] private struct Message { public IntPtr Window; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }

        [DllImport("Magnification.dll", SetLastError = true)] private static extern bool MagInitialize();
        [DllImport("Magnification.dll")] private static extern bool MagUninitialize();
        [DllImport("Magnification.dll", SetLastError = true)] private static extern bool MagShowSystemCursor(bool show);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[] handles, uint milliseconds, uint wake, uint flags);
        [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Message message);
    }
}
