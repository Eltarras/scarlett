using Scarlett.Controls;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Pages
{
    /// <summary>Settings → Overlay and Settings → Graphics: the detailed options behind the Command Center tiles.</summary>
    public sealed partial class ShellPage
    {
        private static string Step((string Id, string Label)[] list, string current, int dir)
        {
            int i = Math.Max(0, Array.FindIndex(list, x => x.Id == current));
            return list[(i + (dir < 0 ? list.Length - 1 : 1)) % list.Length].Id;
        }

        private IReadOnlyList<PadRow> OverlaySettingsRows()
        {
            var d = SettingsStore.Data;
            void Changed() { SettingsStore.Save(); OverlayService.Changed(); }
            var rows = new List<PadRow>
            {
                new() { Label = "Style", Glyph = "",
                    Detail = "The performance overlay drawn over games. The Overlay tile in the Command Center steps through these styles.",
                    Value = () => OverlayService.Styles.Label(d.OverlayStyle),
                    Adjust = dir => { d.OverlayStyle = Step(OverlayService.Styles, d.OverlayStyle, dir); Changed(); } },
                new() { Label = "Position", Glyph = "",
                    Value = () => OverlayService.Positions.Label(d.OverlayPos),
                    Adjust = dir => { d.OverlayPos = Step(OverlayService.Positions, d.OverlayPos, dir); Changed(); } },
                new() { Label = "Size", Glyph = "",
                    Value = () => OverlayService.Sizes.Label(d.OverlaySize),
                    Adjust = dir => { d.OverlaySize = Step(OverlayService.Sizes, d.OverlaySize, dir); Changed(); } },
                PadRow.Section("What each style shows"),
            };
            foreach (var (id, label) in OverlayService.Styles.Where(s => s.Id != "off"))
            {
                rows.Add(new()
                {
                    Label = label, Glyph = "", OpensPage = true,
                    Detail = $"Choose what the {label.ToLowerInvariant()} overlay shows.",
                    Value = () => Summary(OverlayService.ItemsFor(id)),
                    Invoke = () => OpenOverlayItemsPage(id, label),
                });
            }
            return rows;

            static string Summary(List<string> items) =>
                items.Count == 0 ? "Nothing" : items.Count <= 3
                    ? string.Join(", ", items.Select(i => OverlayService.Catalog.Label(i)))
                    : $"{items.Count} items";
        }

        private void OpenOverlayItemsPage(string style, string label)
        {
            var panel = new PadPanel(PanelSide.Full, "Overlay", label, settingsRows: true);
            panel.List.SetRows(OverlayService.Catalog.Select(item => new PadRow
            {
                Label = item.Label,
                Glyph = "",
                Detail = item.Id == "temp" ? "Adds temperatures next to CPU and GPU." : null,
                Value = () => OverlayService.ItemsFor(style).Contains(item.Id) ? "On" : "Off",
                Adjust = _ => OverlayService.Toggle(style, item.Id),
            }).ToList());
            PushSettingsPage(panel, label, $"What the {label.ToLowerInvariant()} overlay shows, in this order.");
        }

        private IReadOnlyList<PadRow> GraphicsSettingsRows()
        {
            string OnOff(AmdGraphics.Feature f) => !f.Supported ? "Not available" : f.On ? "On" : "Off";
            string Amount(AmdGraphics.Feature f) => !f.Supported || !f.On || f.Max <= f.Min ? "—" : $"{100 * (f.Sharpness - f.Min) / (f.Max - f.Min)}%";
            int Nudge(AmdGraphics.Feature f, int dir) => Math.Clamp(f.Sharpness + dir * Math.Max(1, (f.Max - f.Min) / 10), f.Min, f.Max);
            void Report(string? error) { if (error != null) ShowToast(error); }

            return new List<PadRow>
            {
                PadRow.Section("AMD Radeon"),
                new() { Label = "FSR (Radeon Super Resolution)", Glyph = "",
                    Detail = "Upscales games that run full screen at a lower resolution than the display, for more frames with a sharp image. Lower the game's resolution, or use the Resolution tile in the Command Center.",
                    Value = () => OnOff(AmdGraphics.Read().Fsr),
                    Adjust = _ => Report(AmdGraphics.SetFsr(!AmdGraphics.Read().Fsr.On, null)) },
                new() { Label = "FSR sharpness", Glyph = "",
                    Value = () => Amount(AmdGraphics.Read().Fsr),
                    Adjust = dir => { var f = AmdGraphics.Read().Fsr; if (f.On) Report(AmdGraphics.SetFsr(null, Nudge(f, dir))); } },
                new() { Label = "Frame generation (AFMF)", Glyph = "",
                    Detail = "AMD Fluid Motion Frames adds generated frames in DirectX 11 and 12 games for smoother motion. Adds a little input latency.",
                    Value = () => OnOff(AmdGraphics.Read().FrameGen),
                    Adjust = _ => Report(AmdGraphics.SetFrameGen(!AmdGraphics.Read().FrameGen.On)) },
                new() { Label = "Image sharpening", Glyph = "",
                    Detail = "Radeon Image Sharpening makes every game look crisper, especially at lower resolutions.",
                    Value = () => OnOff(AmdGraphics.Read().Sharpening),
                    Adjust = _ => Report(AmdGraphics.SetSharpening(!AmdGraphics.Read().Sharpening.On, null)) },
                new() { Label = "Sharpening amount", Glyph = "",
                    Value = () => Amount(AmdGraphics.Read().Sharpening),
                    Adjust = dir => { var f = AmdGraphics.Read().Sharpening; if (f.On) Report(AmdGraphics.SetSharpening(null, Nudge(f, dir))); } },
            };
        }
    }
}
