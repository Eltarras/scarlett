using Microsoft.UI.Dispatching;
using System;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>Foreground-window changes, delivered on Scarlett's UI dispatcher.</summary>
    internal static class ForegroundMonitor
    {
        private const uint SystemForeground = 0x0003;
        private static readonly WinEventProc Callback = OnWinEvent;
        private static DispatcherQueue? _dispatcher;
        private static DispatcherQueueTimer? _fallback;
        private static IntPtr _hook;
        private static IntPtr _lastWindow;
        private static bool _pending;

        internal static event Action? Changed;

        internal static void Start(DispatcherQueue dispatcher)
        {
            if (_dispatcher != null) return;
            _dispatcher = dispatcher;
            _lastWindow = LaunchMonitor.Foreground;
            _hook = SetWinEventHook(SystemForeground, SystemForeground, IntPtr.Zero, Callback, 0, 0, 0);
            if (_hook != IntPtr.Zero) return;

            DebugLogger.Log("[Focus] foreground hook unavailable; checking once per second");
            _fallback = dispatcher.CreateTimer();
            _fallback.Interval = TimeSpan.FromSeconds(1);
            _fallback.Tick += (_, _) => Notify();
            _fallback.Start();
        }

        internal static void Stop()
        {
            if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
            _fallback?.Stop();
            _fallback = null;
            _dispatcher = null;
        }

        private static void OnWinEvent(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            // Coalesce focus changes before querying the current window or dispatching work.
            if (!_pending && _dispatcher is { } dispatcher) _pending = dispatcher.TryEnqueue(Notify);
        }

        private static void Notify()
        {
            _pending = false;
            if (_dispatcher == null) return;
            var window = LaunchMonitor.Foreground;
            if (window == _lastWindow) return;
            _lastWindow = window;
            Changed?.Invoke();
        }

        private delegate void WinEventProc(IntPtr hook, uint type, IntPtr hwnd, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module,
            WinEventProc callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    }
}
