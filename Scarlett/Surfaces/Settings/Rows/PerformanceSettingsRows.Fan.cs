using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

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

        /// <summary>
        /// The page: one graph (<see cref="FanCurveGraph"/>) over the whole width. Over it whether the curve is in use, and
        /// what Y and X do as buttons for touch; the hints say the same for the controller.
        /// </summary>
        private void OpenFanCurvePage(IFanCurve curve)
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("PerformanceSection"), L10n.Get("FanCurve"), settingsRows: true);
            var graph = new FanCurveGraph(curve, () => Handheld.Current.Sensors?.CpuTemperature) { Touched = panel.RequestFocus };

            var status = new TextBlock { FontSize = TypeRamp.Subtitle, FontWeight = TypeRamp.SemiBold, TextWrapping = TextWrapping.WrapWholeWords };
            var note = new TextBlock { FontSize = TypeRamp.Body, Opacity = 0.75, TextWrapping = TextWrapping.WrapWholeWords };
            Border use = null!, reset = null!; // what they do looks at both
            use = PageButton("Y", L10n.Get("UseThisCurve"), Use);
            reset = PageButton("X", L10n.Get("ResetToDefault"), Reset);
            var head = new Grid { ColumnSpacing = 24, MinHeight = 48 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new StackPanel { Spacing = 2, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { status, note } });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { use, reset } };
            Grid.SetColumn(buttons, 1);
            head.Children.Add(buttons);

            var body = new Grid { RowSpacing = 16 };
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.Children.Add(head);
            Grid.SetRow(graph, 1);
            body.Children.Add(graph);
            panel.SetBody(body);

            // Everything round the graph. Read again as the temperature is: the device may refuse a curve a moment later.
            void Say()
            {
                status.Text = curve.Refused ? L10n.Get("FanCurveNotTaken") : curve.InUse ? L10n.Get("InUse") : L10n.Format("FanCurveNotInUse0", FanModeName());
                status.Foreground = Palette.SharedPaint(curve.Refused ? Palette.DangerText : curve.InUse ? Palette.Accent : Palette.Text);
                bool lowest = curve.Lowest[graph.Picked] > 0 && curve.Speeds[graph.Picked] == curve.Lowest[graph.Picked];
                note.Text = L10n.Get(lowest ? "FanCurveLowest" : "FanCurveDescription");
                use.Visibility = curve.InUse ? Visibility.Collapsed : Visibility.Visible;
                reset.Visibility = curve.Changed ? Visibility.Visible : Visibility.Collapsed;
                var hints = new List<(string, string)> { ("←→", L10n.Get("FanCurveTemperature")), ("↑↓", L10n.Get("FanCurveSpeed")) };
                if (!curve.InUse) hints.Add(("Y", L10n.Get("UseThisCurve")));
                if (curve.Changed) hints.Add(("X", L10n.Get("ResetToDefault")));
                hints.Add(("B", L10n.Get("Back")));
                panel.SettingsHints = hints.ToArray();
                panel.SetHints(panel.SettingsHints);
                panel.List.RefreshValues(); // Settings draws its hints on the list's update
            }
            void SpeedsChanged()
            {
                HostEvents.SettingChanged(nameof(ScarlettSettingsData.FanCurve));
                Say();
            }
            void Use()
            {
                if (curve.InUse || ThemePreview.Holds(PreviewGate.SaveSetting)) return;
                UiSound.Play(ElementSoundKind.Invoke);
                CommandCenterBridge.Run(new JsonObject { ["t"] = "fanMode", ["v"] = FanProfiles.Custom });
                Say();
            }
            void Reset()
            {
                if (!curve.Changed || ThemePreview.Holds(PreviewGate.SaveSetting)) return;
                UiSound.Play(ElementSoundKind.Invoke);
                curve.Reset();
                graph.Refresh();
                SpeedsChanged();
            }
            graph.SpeedChanged = SpeedsChanged;
            graph.Updated = Say;
            panel.FocusChanged = graph.SetActive;
            panel.ExtraInput = button =>
            {
                switch (button)
                {
                    case PadButton.Y: Use(); return true;
                    case PadButton.X: Reset(); return true;
                    case PadButton.A: return true;
                    default: return graph.Handle(button);
                }
            };
            Say();
            Settings.OpenPage(panel, L10n.Get("FanCurve"), wide: true);
        }

        private static string FanModeName() =>
            Handheld.Current.Thermal is { } thermal ? L10n.Get(thermal.KeyFor(SettingsStore.Data.FanMode)) : "";

        /// <summary>A button on the page for touch and the mouse, with the controller's button on it.</summary>
        private static Border PageButton(string glyph, string label, Action press)
        {
            var button = new Border
            {
                CornerRadius = Shape.CornerXXL, BorderThickness = new Thickness(1), Padding = new Thickness(10, 7, 16, 7),
                BorderBrush = new SolidColorBrush(Palette.LightAt(Theming.Opacity.FocusDim)),
                Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Subtle)),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { PadPanel.Glyph(glyph), new TextBlock { Text = label, FontSize = TypeRamp.Body, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center } },
                },
            };
            button.Tapped += (_, e) => { e.Handled = true; press(); };
            return button;
        }
    }
}
