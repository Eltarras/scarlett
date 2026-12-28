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
        private static readonly TimeSpan First = TimeSpan.FromSeconds(2), Again = TimeSpan.FromSeconds(1.5);
        // Scarlett in front but busy (a switch being written, its window minimised for a moment): this many looks, Again apart.
        private const int Tries = 4;
        private static int _asked;
        // The rate before the change that left the screen behind, while Scarlett wasn't in front to free it (0: nothing owed).
        private static int _owedFrom;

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
            if (Newer() || !Off(out _, out _)) return;
            int set = 0;
            double real = 0;
            for (int i = 0; i < Tries; i++)
            {
                await Task.Delay(Again);
                if (Newer() || !Off(out set, out real)) return;
                if (i == 0) DebugLogger.Log($"[Display] the screen runs at {real:0} Hz although {set} Hz is set, after a game preset changed the refresh rate from {before}");
                if (!PresetScreenRules.StayedBehind(before, set, real)) return;
                if (!await GamePresets.MayFreeScreenAsync()) continue;
                if (Newer()) return;
                // Once for this change, whatever comes of it.
                var (done, said) = CommandCenterBridge.RenewDisplayMode();
                if (done)
                {
                    await Task.Delay(First);
                    if (Newer()) return;
                    said += Off(out set, out real) ? $", but it still runs at {real:0} Hz" : $", it runs at {real:0} Hz again";
                }
                DebugLogger.Log($"[Display] freeing the screen: {said}");
                return;
            }
            Volatile.Write(ref _owedFrom, before);
            if (Newer()) Volatile.Write(ref _owedFrom, 0);
            else DebugLogger.Log("[Display] the screen is freed when Scarlett is next in front");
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
