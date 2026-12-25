using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Devices;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    // Settings → Performance → Fan curve: the fans' speed at each temperature, followed while Fan mode is Custom. What can be
    // set, and how it reaches the fans, is the device's (IFanCurve).
    internal sealed partial class PerformanceSettingsRows
    {
        /// <summary>The row under Fan mode that opens the page. The curve can be set before it is used.</summary>
        private PadRow FanCurveRow(IFanCurve curve) => new()
        {
            Label = L10n.Get("FanCurve"), Glyph = "\uE9D9", Indent = true, OpensPage = true,
            Detail = L10n.Get("FanCurveDescription"),
            Blocked = NeedsPerformanceControl,
            Value = () => L10n.Get(curve.Changed ? "Custom" : "Default"),
            Note = () => FanCurveNote(curve),
            Invoke = () => OpenFanCurvePage(curve),
        };

        private static string? FanCurveNote(IFanCurve curve) =>
            !curve.InUse ? L10n.Get("FanCurveUnused") : curve.Refused ? L10n.Get("FanCurveNotTaken") : null;

        private void OpenFanCurvePage(IFanCurve curve)
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Performance"), L10n.Get("FanCurve"), settingsRows: true);
            void Changed()
            {
                HostEvents.SettingChanged(nameof(ScarlettSettingsData.FanCurve));
                panel.List.RefreshValues(); // the other speeds make way for the one stepped
            }
            var rows = new List<PadRow>();
            // Said once, over the speeds: it is true of all of them.
            if (!curve.InUse) rows.Add(PadRow.Section(L10n.Get("FanCurveUnused")));
            rows.AddRange(curve.Temperatures.Select((temperature, i) => new PadRow
            {
                Label = $"{temperature} °C", Glyph = "\uE9CA", Stepper = true,
                Value = () => $"{curve.Speeds[i]}%",
                Note = () => curve.Refused ? L10n.Get("FanCurveNotTaken")
                    : curve.Lowest[i] > 0 && curve.Speeds[i] == curve.Lowest[i] ? L10n.Get("FanCurveLowest") : null,
                Fraction = () => curve.Speeds[i] / 100.0,
                Adjust = dir => { curve.Step(i, dir); Changed(); },
            }));
            rows.Add(new PadRow
            {
                Label = L10n.Get("ResetToDefault"), Glyph = "\uE777",
                Dimmed = () => !curve.Changed,
                Invoke = () => { curve.Reset(); Changed(); },
            });
            panel.List.SetRows(rows);
            Settings.OpenPage(panel, L10n.Get("FanCurve"), L10n.Get("FanCurveDescription"));
        }
    }
}
