using Microsoft.Win32;
using System;
using System.Collections.Generic;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The ROG Ally models Scarlett's power control is made for. Power limits are only ever written on one
    /// of these: other ASUS machines (ROG laptops, desktops) expose the same firmware interface but have very
    /// different safe ranges.
    /// </summary>
    public sealed record AllyModel(string Name, string BoardPrefix, int MaxWatts)
    {
        internal static IReadOnlyList<AllyModel> Models { get; } = new AllyModel[]
        {
            new("ROG Xbox Ally X", "RC73X", 35),
            new("ROG Xbox Ally", "RC73Y", 20),
            new("ROG Ally X", "RC72L", 35),
            new("ROG Ally", "RC71L", 30),
        };

        private static readonly Lazy<AllyModel?> Detected = new(Detect);

        /// <summary>This device, or null when it isn't a known ROG Ally.</summary>
        public static AllyModel? Current => Detected.Value;

        private static AllyModel? Detect()
        {
            try
            {
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                string maker = bios?.GetValue("SystemManufacturer") as string ?? "";
                string product = bios?.GetValue("SystemProductName") as string ?? ""; // e.g. "ROG Xbox Ally X RC73XA_RC73XA"
                if (!maker.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase)) return null;
                foreach (var model in Models)
                    if (product.Contains(model.BoardPrefix, StringComparison.OrdinalIgnoreCase)) return model;
                DebugLogger.Log($"[Power] not a known ROG Ally: {maker} / {product}");
                return null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Power] model check failed: {ex.Message}");
                return null;
            }
        }
    }
}
