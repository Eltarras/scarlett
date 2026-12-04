using Scarlett.Services.Power;
using System;
using System.IO;

namespace Scarlett.Services
{
    /// <summary>
    /// Development only: look at Scarlett as it appears on a Legion Go, on a PC that isn't one. A file named
    /// dev-device in the app's LocalState folder holding Lenovo's product id ("83E1", "83N0", "83L3"…) makes Scarlett
    /// detect that model. Nothing is sent to the hardware and Legion Space is left alone: power control only logs
    /// what it would do. F1 and F2 stand in for the Legion L and Legion R buttons.
    /// </summary>
    internal static class DevPreview
    {
        internal static bool Active => LegionModel.PreviewProduct != null;

        /// <summary>Called first thing at startup, before anything asks which device this is.</summary>
        internal static void Load()
        {
            try
            {
                string file = Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "dev-device");
                if (!File.Exists(file)) return;
                string product = File.ReadAllText(file).Trim();
                if (product.Length == 0) return;
                LegionModel.PreviewProduct = product;
                DebugLogger.Log($"[Dev] previewing device '{product}': hardware calls are logged, not made");
            }
            catch (Exception ex) { DebugLogger.Log($"[Dev] device preview not loaded: {ex.Message}"); }
        }
    }
}
