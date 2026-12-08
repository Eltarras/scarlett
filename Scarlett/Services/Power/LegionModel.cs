using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The Lenovo Legion Go models Scarlett's power control and extra buttons are made for. Power limits are only
    /// ever written on one of these: Legion laptops expose the same firmware interface with very different ranges.
    /// Product IDs and limits follow the open-source tools that already drive these devices (facts only: none of
    /// their code or assets are included, since their licenses differ from Scarlett's):
    ///   Handheld Companion  https://github.com/Valkirie/HandheldCompanion/tree/main/HandheldCompanion/Devices/Lenovo
    ///   Handheld Daemon     https://github.com/hhd-dev/hhd/tree/master/src/adjustor/drivers/lenovo
    ///                       https://github.com/hhd-dev/hhd/tree/master/src/hhd/device/legion_go
    /// Nothing here has been checked on a device by Scarlett's author.
    /// </summary>
    /// <param name="Id">Device profile id, shared with <see cref="ExperimentalHandheld"/>.</param>
    /// <param name="MaxWatts">Highest sustained limit. Where the two references disagree (Go S: 30 and 33/40), the lower one.</param>
    /// <param name="Controller">Which controller protocol carries the Legion L / Legion R buttons.</param>
    /// <param name="Presets">Lenovo's own modes, with the sustained limit each stands for on this model, lowest first.</param>
    internal sealed record LegionModel(string Id, string Name, int MaxWatts, (string Name, int Watts)[] Presets,
        LegionControllerKind Controller, params string[] ProductIds)
    {
        /// <summary>Lowest limit Scarlett writes. Handheld Daemon treats anything under 7 W as outside the device's spec.</summary>
        internal const int MinWatts = 7;

        // Handheld Companion gives every model 8, 15 and 25 W. Handheld Daemon puts the original Go's Performance mode at
        // 20 W and the Go S's at 25 W (performance_tdp in
        // https://github.com/hhd-dev/hhd/blob/master/src/adjustor/drivers/lenovo/__init__.py).
        private static readonly (string Name, int Watts)[] LenovoModes = { ("Quiet", 8), ("Balanced", 15), ("Performance", 25) };

        internal static IReadOnlyList<LegionModel> Models { get; } = new LegionModel[]
        {
            // Performance at 20 W on the original Go: Handheld Daemon's performance_tdp (above).
            new("legion-go", "Lenovo Legion Go", 30, new[] { ("Quiet", 8), ("Balanced", 15), ("Performance", 20) },
                LegionControllerKind.Detachable, "83E1"),
            new("legion-go-2", "Lenovo Legion Go 2", 35, LenovoModes, LegionControllerKind.Detachable, "83N0", "83N1"),
            new("legion-go-s", "Lenovo Legion Go S", 30, LenovoModes, LegionControllerKind.BuiltIn, "83L3", "83N6", "83Q2", "83Q3"),
        };

        /// <summary>
        /// The limit to write: <paramref name="watts"/> inside Scarlett's range for the model, narrowed to the firmware's own
        /// range when it gave one that makes sense. The firmware's range never widens Scarlett's.
        /// </summary>
        internal static int Clamp(int watts, int maxWatts, (uint Min, uint Max, uint Step)? firmware)
        {
            int low = MinWatts, high = maxWatts;
            if (firmware is { } r && r.Max >= r.Min && r.Max >= MinWatts)
            {
                if (r.Max < high) high = (int)r.Max;
                if (r.Min > low && r.Min <= high) low = (int)r.Min;
            }
            return Math.Clamp(watts, low, high);
        }

        private static readonly Lazy<LegionModel?> Detected = new(Detect);

        /// <summary>Development only (see DevPreview): detect this product id instead of the PC Scarlett runs on.</summary>
        internal static string? PreviewProduct { get; set; }

        /// <summary>This device, or null when it isn't a known Legion Go.</summary>
        public static LegionModel? Current => Detected.Value;

        /// <param name="product">SystemProductName: Lenovo's machine type ("83E1").</param>
        /// <param name="bios">BIOSVersion. Some original Legion Go units report no usable product name, so their BIOS family
        /// ("N3CN…", which only the original Go uses) identifies them instead, as Handheld Daemon does.</param>
        internal static LegionModel? Match(string maker, string boardMaker, string product, string bios = "")
        {
            if (!IsLenovo(maker) && !IsLenovo(boardMaker)) return null;
            product = product.Trim();
            foreach (var model in Models)
                if (model.ProductIds.Contains(product, StringComparer.OrdinalIgnoreCase)) return model;
            return bios.Trim().StartsWith("N3CN", StringComparison.OrdinalIgnoreCase) ? Models[0] : null;
        }

        private static bool IsLenovo(string maker) => maker.Trim().Equals("LENOVO", StringComparison.OrdinalIgnoreCase);

        private static LegionModel? Detect()
        {
            try
            {
                if (PreviewProduct is { } preview) return Match("LENOVO", "LENOVO", preview);
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                string Read(string field) => bios?.GetValue(field) as string ?? "";
                return Match(Read("SystemManufacturer"), Read("BaseBoardManufacturer"), Read("SystemProductName"), Read("BIOSVersion"));
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Power] Legion model check failed: {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Values of Lenovo's firmware interface (see <see cref="LenovoWmi"/>): its modes, and the feature ids of the
    /// Custom mode's power limits.
    /// </summary>
    internal static class LenovoFirmware
    {
        internal const uint ModeQuiet = 1, ModeBalanced = 2, ModePerformance = 3, ModeCustom = 255;

        // Feature ids for the custom mode's limits (watts). Names as in the Linux driver; in brackets, the AMD term.
        internal const uint SustainedLimit = 0x0102FF00;    // ppt_pl1_spl (SPL)
        internal const uint CrossLoadingLimit = 0x0106FF00; // ppt_cpu_cl
        internal const uint SlowBoostLimit = 0x0101FF00;    // ppt_pl2_sppt (sPPT)
        internal const uint FastBoostLimit = 0x0103FF00;    // ppt_pl3_fppt (fPPT)

        /// <summary>The limits Handheld Companion writes for one power setting, in its order: long term, then short term.</summary>
        internal static readonly uint[] PowerLimits = { SustainedLimit, CrossLoadingLimit, SlowBoostLimit, FastBoostLimit };
    }

    internal enum LegionControllerKind
    {
        /// <summary>Legion Go and Go 2: two detachable controllers behind one USB device (17EF:6182–6185, 61EB–61EE).</summary>
        Detachable,
        /// <summary>Legion Go S: built-in controls (1A86:E310, E311).</summary>
        BuiltIn,
    }
}
