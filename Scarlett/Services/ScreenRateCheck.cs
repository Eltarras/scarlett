using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// After Scarlett changed the refresh rate for a game preset: does the screen really run at it? On the Legion Go 2 it
    /// has stayed at 30 with 144 Hz set (PresetScreenRules). Windows' compositor knows the real rate, so this asks it once,
    /// a moment after the change, and once more if it differs; only a difference that lasts is logged. Nothing runs
    /// between changes.
    /// </summary>
    internal static class ScreenRateCheck
    {
        private static readonly TimeSpan First = TimeSpan.FromSeconds(2), Again = TimeSpan.FromSeconds(4);
        private static int _asked;

        /// <summary>The refresh rate was just changed. Any thread; returns at once. A newer change takes over from an older look.</summary>
        internal static void Soon()
        {
            int asked = Interlocked.Increment(ref _asked);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(First);
                    if (asked != Volatile.Read(ref _asked) || !Off(out _, out _)) return;
                    await Task.Delay(Again);
                    if (asked != Volatile.Read(ref _asked) || !Off(out int set, out double real)) return;
                    DebugLogger.Log($"[Display] the screen runs at {real:0} Hz although {set} Hz is set, {(First + Again).TotalSeconds:0} s after a game preset changed the refresh rate");
                }
                catch (Exception ex) { DebugLogger.Log($"[Display] the screen's real refresh rate couldn't be checked: {ex.Message}"); }
            });
        }

        private static bool Off(out int set, out double real)
        {
            set = CommandCenterBridge.CurrentRefreshHz();
            real = CompositorHz();
            return PresetScreenRules.RateIsOff(set, real);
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
