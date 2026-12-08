using Microsoft.UI.Dispatching;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// When the user last touched the device, from every source Scarlett hears: the controller (ControllerInput while
    /// Scarlett is in front, the controller's raw reports through BackgroundGamepad while another window is), the
    /// device buttons (AllyButtons), the power button (PowerButtonService), and touch, keyboard and mouse through
    /// Windows' own last-input time (GetLastInputInfo, looked at once a second). Used by Sleep when idle.
    /// </summary>
    internal static class UserActivity
    {
        /// <summary>The <see cref="Input"/> event comes at most this often; the time itself is always kept.</summary>
        private static readonly long RaiseEvery = Stopwatch.Frequency / 4;
        private static readonly TimeSpan WindowsLook = TimeSpan.FromSeconds(1);

        private static long _last, _lastRaised;
        // 1 while a late Input event is queued for input that came too soon after the last one.
        private static int _trailing;
        private static DispatcherQueue? _ui;
        private static DispatcherQueueTimer? _windowsTimer;
        private static uint _windowsTick;
        private static bool _windowsTickKnown, _windowsFailed;

        /// <summary><see cref="Stopwatch.GetTimestamp"/> of the latest user input from any source; 0 if none yet.</summary>
        public static long LastInputTimestamp => Interlocked.Read(ref _last);

        /// <summary>Whether there was user input after this <see cref="Stopwatch.GetTimestamp"/>.</summary>
        public static bool InputSince(long stopwatchTimestamp) => LastInputTimestamp > stopwatchTimestamp;

        /// <summary>User input happened. Raised on the UI thread, a few times a second at most.</summary>
        public static event Action? Input;

        /// <summary>Start listening (the power button, Windows' last-input time). Once is enough; later calls do nothing.</summary>
        public static void Init(DispatcherQueue ui)
        {
            if (Interlocked.CompareExchange(ref _ui, ui, null) != null) return;
            Sleep.PowerButtonService.Pressed += _ => Note();
            Sleep.PowerButtonService.Down += () => Note();
            _windowsTimer = ui.CreateTimer();
            _windowsTimer.Interval = WindowsLook;
            _windowsTimer.IsRepeating = true;
            _windowsTimer.Tick += (_, _) => LookAtWindows();
            _windowsTimer.Start();
            LookAtWindows();
        }

        /// <summary>User input now, from any thread. Cheap: a stored time, and now and then a queued event.</summary>
        internal static void Note() => Note(Stopwatch.GetTimestamp());

        /// <summary>User input at this <see cref="Stopwatch.GetTimestamp"/> (never moves the time back).</summary>
        internal static void Note(long timestamp)
        {
            KeepLatest(timestamp);
            long now = Stopwatch.GetTimestamp();
            long raised = Interlocked.Read(ref _lastRaised);
            if (now - raised >= RaiseEvery && Interlocked.CompareExchange(ref _lastRaised, now, raised) == raised)
            {
                _ui?.TryEnqueue(() => Input?.Invoke());
                return;
            }
            // Too soon after the last event: one late event follows, so input that comes in a burst is never missed.
            if (_ui == null || Interlocked.CompareExchange(ref _trailing, 1, 0) != 0) return;
            _ui.TryEnqueue(async () =>
            {
                try { await System.Threading.Tasks.Task.Delay(TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 4)); }
                finally
                {
                    Interlocked.Exchange(ref _lastRaised, Stopwatch.GetTimestamp());
                    Interlocked.Exchange(ref _trailing, 0);
                }
                Input?.Invoke();
            });
        }

        /// <summary>Look at Windows' last-input time now rather than at the next once-a-second look (UI thread).</summary>
        internal static void LookNow()
        {
            if (_ui != null) LookAtWindows();
        }

        /// <summary>
        /// Windows' last-input time: touch, keyboard and mouse (including input Scarlett sends for the controller). A
        /// tick count (GetTickCount), wrapping after 49 days, so only differences are used, as unsigned numbers.
        /// </summary>
        private static void LookAtWindows()
        {
            if (_windowsFailed) return;
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info))
            {
                _windowsFailed = true;
                _windowsTimer?.Stop();
                DebugLogger.Log($"[Sleep] idle: Windows' last input time can't be read ({Marshal.GetLastWin32Error()}); touch, keyboard and mouse aren't seen");
                return;
            }
            if (_windowsTickKnown && info.dwTime == _windowsTick) return;
            bool first = !_windowsTickKnown;
            _windowsTick = info.dwTime;
            _windowsTickKnown = true;
            uint ageMs = unchecked((uint)Environment.TickCount - info.dwTime);
            // Anything older than a day says nothing useful (and a clock oddity shouldn't count as input now).
            if (ageMs > 24u * 60 * 60 * 1000) return;
            long at = Stopwatch.GetTimestamp() - (long)(ageMs * (double)Stopwatch.Frequency / 1000);
            // The first look only learns the time: it isn't news to anyone listening.
            if (first) KeepLatest(at);
            else Note(at);
        }

        private static void KeepLatest(long timestamp)
        {
            long seen = Interlocked.Read(ref _last);
            while (timestamp > seen)
            {
                long was = Interlocked.CompareExchange(ref _last, timestamp, seen);
                if (was == seen) return;
                seen = was;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    }
}
