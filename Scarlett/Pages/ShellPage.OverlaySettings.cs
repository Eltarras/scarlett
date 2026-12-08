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
        /// <summary>Where an id sits in one of the overlay lists (the first entry when it isn't there).</summary>
        private static int IndexOf((string Id, string Key)[] list, string current) =>
            Math.Max(0, Array.FindIndex(list, x => x.Id == current));

        private static string[] Labels((string Id, string Key)[] list) => list.Select(x => list.Label(x.Id)).ToArray();

        private IReadOnlyList<PadRow> OverlaySettingsRows()
        {
            var d = SettingsStore.Data;
            void Changed() { SettingsStore.Save(); OverlayService.Changed(); }
            string? OverlayOff() => d.OverlayStyle == "off" ? L10n.Get("UsedWhenTheOverlayIsOn") : null;
            var rows = new List<PadRow>
            {
                new() { Label = L10n.Get("Style"), Glyph = "",
                    Detail = L10n.Get("StyleDescription"),
                    Options = Labels(OverlayService.Styles),
                    Selected = () => IndexOf(OverlayService.Styles, d.OverlayStyle),
                    Choose = i => { d.OverlayStyle = OverlayService.Styles[i].Id; Changed(); } },
                new() { Label = L10n.Get("Position"), Glyph = "",
                    Indent = true, Note = OverlayOff,
                    Options = Labels(OverlayService.Positions),
                    Selected = () => IndexOf(OverlayService.Positions, d.OverlayPos),
                    Choose = i => { d.OverlayPos = OverlayService.Positions[i].Id; Changed(); } },
                new() { Label = L10n.Get("Size"), Glyph = "",
                    Indent = true, Note = OverlayOff,
                    Options = Labels(OverlayService.Sizes),
                    Selected = () => IndexOf(OverlayService.Sizes, d.OverlaySize),
                    Choose = i => { d.OverlaySize = OverlayService.Sizes[i].Id; Changed(); } },
            };
            rows.AddRange(FrameCounterSetupRows());
            rows.Add(PadRow.Section(L10n.Get("WhatEachStyleShows")));
            foreach (var (id, key) in OverlayService.Styles.Where(s => s.Id != "off"))
            {
                string label = L10n.Get(key);
                rows.Add(new()
                {
                    Label = label, Glyph = "", OpensPage = true,
                    Detail = L10n.Format("ChooseWhatThe0OverlayShows", label.ToLowerInvariant()),
                    Value = () => Summary(OverlayService.ItemsFor(id)),
                    Invoke = () => OpenOverlayItemsPage(id, label),
                });
            }
            return rows;

            static string Summary(List<string> items) =>
                items.Count == 0 ? L10n.Get("Nothing") : items.Count <= 3
                    ? string.Join(", ", items.Select(i => OverlayService.Catalog.Label(i)))
                    : L10n.Format("0Items", items.Count);
        }

        /// <summary>
        /// The frame counter's one-time setup while this account can't read frame times (FpsService.Status): the action
        /// while it is needed; while an earlier setup waits for a sign-out, that fact and the same action, which turns it
        /// on now without signing out; nothing once it works.
        /// </summary>
        private IEnumerable<PadRow> FrameCounterSetupRows()
        {
            switch (FpsService.Status)
            {
                case "setup":
                    yield return PadRow.Section(L10n.Get("FrameCounter"));
                    yield return new() { Label = L10n.Get("SetUpFrameCounter"), Glyph = "\uEC4A",
                        Detail = L10n.Get("SetUpFrameCounterOnceDescription"),
                        Invoke = RunFpsSetup };
                    break;
                case "signin":
                    yield return PadRow.Section(L10n.Get("FrameCounter"));
                    yield return new() { Label = L10n.Get("FrameCounterSetupStatus"), Glyph = "\uEC4A", Fact = true,
                        Value = () => L10n.Get("FrameCounterSignOutNeeded"),
                        Detail = L10n.Get("FrameCounterSetUpSignOutOrRestart") };
                    yield return new() { Label = L10n.Get("SetUpFrameCounter"), Glyph = "\uEC4A",
                        Detail = L10n.Get("FinishFrameCounterSetupDescription"),
                        Invoke = RunFpsSetup };
                    break;
            }
        }

        /// <summary>
        /// Run the frame counter's setup (Settings → Overlay, the in-game menu's overlay card) and say how it went: on,
        /// set up (sign out and back in), the admin prompt declined, or not done. The rows that offered it follow the new status.
        /// </summary>
        private async void RunFpsSetup()
        {
            if (FpsService.SetupRunning) return;
            ShowToast(L10n.Get("ApproveAdminPromptFrameCounter"), spinner: true, ms: 120000);
            FpsSetupResult? result;
            try { result = await FpsService.SetupAsync(); }
            catch (Exception ex) { DebugLogger.Log("[FPS] setup crashed: " + ex.Message); result = FpsSetupResult.Failed; }
            if (result is not FpsSetupResult r) return;
            ShowToast(CommandCenterBridge.FpsSetupMessage(r) ?? L10n.Get("FrameCounterSetUpSignOutOrRestart"), ms: 6000);
            ActiveSettings?.Rebuild();
            if (_menuOpen && _menuTab == MenuTab.Performance) FillMenuBody();
        }

        private void OpenOverlayItemsPage(string style, string label)
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Overlay"), label, settingsRows: true);
            panel.List.SetRows(OverlayService.Catalog.Select(item => new PadRow
            {
                Label = L10n.Get(item.Key),
                Detail = item.Id == "temp" ? L10n.Get("AddsTemperaturesNextToCpuAndGpu") : null,
                IsOn = () => OverlayService.ItemsFor(style).Contains(item.Id),
                Adjust = _ => OverlayService.Toggle(style, item.Id),
            }).ToList());
            PushSettingsPage(panel, label, L10n.Format("WhatThe0OverlayShowsInThisOrder", label.ToLowerInvariant()));
        }

        private IReadOnlyList<PadRow> GraphicsSettingsRows()
        {
            // Without the AMD driver's support a row can't be used ("Not available" before, now with the reason).
            string? Unsupported(AmdGraphics.Feature f) => f.Supported ? null : L10n.Get("NotAvailableWithThisGraphicsDriver");
            string? Needs(AmdGraphics.Feature f, string parent) => Unsupported(f) ?? (f.On ? null : L10n.Format("Needs0", L10n.Get(parent)));
            string Amount(AmdGraphics.Feature f) => !f.Supported || !f.On || f.Max <= f.Min ? "—" : $"{100 * (f.Sharpness - f.Min) / (f.Max - f.Min)}%";
            int Nudge(AmdGraphics.Feature f, int dir) => Math.Clamp(f.Sharpness + dir * Math.Max(1, (f.Max - f.Min) / 10), f.Min, f.Max);
            void Report(string? error) { if (error != null) ShowToast(error); }

            return new List<PadRow>
            {
                PadRow.Section(L10n.Get("AMDRadeon")),
                new() { Label = L10n.Get("Fsr4Upscaling"), Glyph = "",
                    Detail = L10n.Get("Fsr4UpscalingDescription"),
                    IsOn = () => AmdGraphics.Read().Fsr4.On, Blocked = () => Unsupported(AmdGraphics.Read().Fsr4),
                    Adjust = _ => Report(AmdGraphics.SetFsr4(!AmdGraphics.Read().Fsr4.On)) },
                new() { Label = L10n.Get("RSRRadeonSuperResolution"), Glyph = "",
                    Detail = L10n.Get("RSRRadeonSuperResolutionDescription"),
                    IsOn = () => AmdGraphics.Read().Rsr.On, Blocked = () => Unsupported(AmdGraphics.Read().Rsr),
                    Adjust = _ => Report(AmdGraphics.SetRsr(!AmdGraphics.Read().Rsr.On, null)) },
                new() { Label = L10n.Get("RSRSharpness"), Glyph = "",
                    Stepper = true, Indent = true, Blocked = () => Needs(AmdGraphics.Read().Rsr, "RSRRadeonSuperResolution"),
                    Value = () => Amount(AmdGraphics.Read().Rsr),
                    Adjust = dir => { var f = AmdGraphics.Read().Rsr; if (f.On) Report(AmdGraphics.SetRsr(null, Nudge(f, dir))); } },
                new() { Label = L10n.Get("FrameGenerationAFMF"), Glyph = "",
                    Detail = L10n.Get("FrameGenerationAFMFDescription"),
                    IsOn = () => AmdGraphics.Read().FrameGen.On, Blocked = () => Unsupported(AmdGraphics.Read().FrameGen),
                    Adjust = _ => Report(AmdGraphics.SetFrameGen(!AmdGraphics.Read().FrameGen.On)) },
                new() { Label = L10n.Get("ImageSharpening"), Glyph = "",
                    Detail = L10n.Get("ImageSharpeningDescription"),
                    IsOn = () => AmdGraphics.Read().Sharpening.On, Blocked = () => Unsupported(AmdGraphics.Read().Sharpening),
                    Adjust = _ => Report(AmdGraphics.SetSharpening(!AmdGraphics.Read().Sharpening.On, null)) },
                new() { Label = L10n.Get("SharpeningAmount"), Glyph = "",
                    Stepper = true, Indent = true, Blocked = () => Needs(AmdGraphics.Read().Sharpening, "ImageSharpening"),
                    Value = () => Amount(AmdGraphics.Read().Sharpening),
                    Adjust = dir => { var f = AmdGraphics.Read().Sharpening; if (f.On) Report(AmdGraphics.SetSharpening(null, Nudge(f, dir))); } },
            };
        }
    }
}
