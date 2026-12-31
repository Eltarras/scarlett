using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// After Scarlett changed the refresh rate for a game preset: does the screen really run at it? On the Legion Go 2 it
    /// has stayed at a game's 30 or 60 with 144 Hz set (PresetScreenRules). Windows' compositor knows the real rate, so this
    /// asks it a moment after the change, and once more if it differs. A screen that stayed at the rate it had before is
    /// freed once, when Scarlett is in front: another resolution for a moment, then back. Nothing runs between changes.
    /// </summary>
    internal static class ScreenRateCheck
    {
        private static readonly TimeSpan First = TimeSpan.FromSeconds(2), Again = TimeSpan.FromSeconds(1.5), Later = TimeSpan.FromSeconds(10);
        // A screen that stayed behind and can't be freed yet (a game or a menu in front, a switch being written, the sleep
        // flow): this many looks Again apart, then this many Later apart. Scarlett coming in front looks at once (InFront).
        private const int SoonLooks = 4, LaterLooks = 30;
        private static int _asked;
        // The rate before the change that left the screen behind, while it can't be freed yet (0: nothing owed).
        private static int _owedFrom;
        // The rate the screen was last found stuck at, until it is found right again: another game's preset can come and
        // go in between, and the screen is then still at the first one's rate.
        private static int _stuckAt;
        // The switch was made and changed nothing: not tried again while Scarlett runs, or every way Home would flicker.
        private static volatile bool _gaveUp;

        /// <summary>
        /// The refresh rate was just changed from <paramref name="before"/> (0: not known). Any thread; returns at once. A
        /// newer change takes over from an older look.
        /// </summary>
        internal static void Soon(int before)
        {
            int asked = Interlocked.Increment(ref _asked);
            Volatile.Write(ref _owedFrom, 0);
            _ = Task.Run(async () =>
            {
                try { await Look(asked, before); }
                catch (Exception ex) { DebugLogger.Log($"[Display] the screen's real refresh rate couldn't be checked: {ex.Message}"); }
            });
        }

        /// <summary>Scarlett came in front (UI thread): a screen left behind meanwhile is looked at again. Nothing otherwise.</summary>
        internal static void InFront()
        {
            int before = Interlocked.Exchange(ref _owedFrom, 0);
            if (before > 0) Soon(before);
        }

        private static async Task Look(int asked, int before)
        {
            bool Newer() => asked != Volatile.Read(ref _asked);
            await Task.Delay(First);
            if (Newer()) return;
            if (Runs(out int set, out double real) == true) { Volatile.Write(ref _stuckAt, 0); return; }
            bool said = false;
            for (int i = 0; i < SoonLooks + LaterLooks; i++)
            {
                await Task.Delay(i < SoonLooks ? Again : Later);
                if (Newer()) return;
                bool? right = Runs(out set, out real);
                if (right == true) { Volatile.Write(ref _stuckAt, 0); Volatile.Write(ref _owedFrom, 0); return; }
                if (right == null)
                {
                    // Nothing found wrong yet, and not asleep either (on a TV or monitor, say): nothing to wait for.
                    if (!said && Sleep.SleepCoordinator.Current == Sleep.SleepFlowState.Idle) return;
                    Volatile.Write(ref _owedFrom, before);
                    if (!Newer()) continue;
                    Volatile.Write(ref _owedFrom, 0);
                    return;
                }
                bool first = !said;
                said = true;
                if (first) DebugLogger.Log($"[Display] the screen runs at {real:0} Hz although {set} Hz is set, after a game preset changed the refresh rate from {before}");
                if (PresetScreenRules.StayedBehind(before, set, real)) Volatile.Write(ref _stuckAt, before);
                else if (PresetScreenRules.StayedBehind(Volatile.Read(ref _stuckAt), set, real)) before = Volatile.Read(ref _stuckAt);
                else { Volatile.Write(ref _owedFrom, 0); return; }
                if (_gaveUp) { Volatile.Write(ref _owedFrom, 0); return; }
                if (!await GamePresets.MayFreeScreenAsync())
                {
                    if (first) DebugLogger.Log("[Display] the screen is freed once Scarlett is in front with nothing else going on");
                    Volatile.Write(ref _owedFrom, before);
                    if (!Newer()) continue;
                    Volatile.Write(ref _owedFrom, 0);
                    return;
                }
                Volatile.Write(ref _owedFrom, 0);
                var (done, what) = CommandCenterBridge.RenewDisplayMode(set, () => !Newer() && GameSession.IsForeground(App.MainHwnd));
                if (!done)
                {
                    if (first) DebugLogger.Log($"[Display] freeing the screen: not now ({what})");
                    Volatile.Write(ref _owedFrom, before);
                    if (Newer()) { Volatile.Write(ref _owedFrom, 0); return; }
                    continue;
                }
                await Task.Delay(First);
                if (Newer()) { DebugLogger.Log($"[Display] freeing the screen: {what}"); return; }
                bool still = Runs(out set, out real) == false;
                _gaveUp = still;
                if (!still) Volatile.Write(ref _stuckAt, 0);
                DebugLogger.Log($"[Display] freeing the screen: {what}, {(still ? $"but it still runs at {real:0} Hz: not tried again until Scarlett restarts" : $"it runs at {real:0} Hz again")}");
                return;
            }
            // Not freed in all that time: Scarlett coming in front still looks once more (_owedFrom).
        }

        /// <summary>
        /// Whether the device's own screen runs at the rate that is set. Null when it can't be told now: a rate that can't
        /// be read, the desktop on another display, or the sleep flow at work (the screen off, a virtual display).
        /// </summary>
        private static bool? Runs(out int set, out double real)
        {
            set = CommandCenterBridge.CurrentRefreshHz();
            real = CompositorHz();
            if (set <= 0 || real <= 0 || Sleep.SleepCoordinator.Current != Sleep.SleepFlowState.Idle || !BuiltInDisplay.Contains(App.MainHwnd)) return null;
            return !PresetScreenRules.RateIsOff(set, real);
        }

        /// <summary>The refresh rate Windows' compositor runs at (DWM_TIMING_INFO.rateRefresh), 0 when it can't be told.</summary>
        private static double CompositorHz()
        {
            // DWM_TIMING_INFO is packed to one byte: its size, then the rate as two numbers. The rest isn't read.
            var info = new byte[TimingInfoSize];
            BitConverter.GetBytes(TimingInfoSize).CopyTo(info, 0);
            if (DwmGetCompositionTimingInfo(IntPtr.Zero, info) != 0) return 0;
            uint per = BitConverter.ToUInt32(info, 8);
            return per == 0 ? 0 : (double)BitConverter.ToUInt32(info, 4) / per;
        }

        private const int TimingInfoSize = 292;
        [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(IntPtr window, [In, Out] byte[] info);
    }
}
