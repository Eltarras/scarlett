using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Windows.Foundation;
using Windows.Gaming.Input;
using Windows.UI;

namespace Scarlett.Controls
{
    /// <summary>
    /// Displays the active controller, selected input, and mapping output.
    /// </summary>
    internal static class ControllerMapPreview
    {
        internal static readonly Color Accent = C(0x84, 0xE0, 0x8C);
        internal static readonly Color AccentDark = C(0x0B, 0x1A, 0x0C);
        private static readonly ISet<GamepadInputId> EmptyMap = new HashSet<GamepadInputId>();

        public static bool HasExternalController()
        {
            try
            {
                foreach (var controller in RawGameController.RawGameControllers)
                {
                    var vid = controller.HardwareVendorId;
                    var pid = controller.HardwareProductId;
                    bool builtIn = AllyController.IsBuiltInGamepad(vid, pid) || LegionButtons.IsBuiltInGamepad(vid, pid);
                    bool virtualPad = vid == 0x28DE || (vid == 0x045E && pid == 0x028E);
                    if (!builtIn && !virtualPad && Gamepad.FromGameController(controller) != null) return true;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Controller] enumeration failed: {ex.Message}"); }
            return false;
        }

        public static FrameworkElement Create(DeviceProfile? device, GamepadInputId? selected = null,
            string? buttonName = null, string? key = null, ISet<GamepadInputId>? mapped = null)
        {
            mapped ??= EmptyMap;
            FrameworkElement model = device?.Ally is { } ally
                ? AllyPhotoPreview.Create(ally.BoardPrefix, selected, mapped, buttonName, key, () => Pad(selected, mapped, key))
                : LegionDrawing.Create(device?.Id, selected, mapped, buttonName, key) ?? Pad(selected, mapped, key);
            return new Viewbox { Child = model, Stretch = Stretch.Uniform, MaxHeight = 300 };
        }

        // ------------------------------------------------------------------ generic gamepad (external controller)

        private const string PadBody =
            "M200,46 L440,46 C486,46 514,58 530,84 C552,120 572,180 584,230 C594,270 578,292 552,292 C530,292 514,276 498,256 " +
            "C484,238 470,228 448,228 L192,228 C170,228 156,238 142,256 C126,276 110,292 88,292 C62,292 46,270 56,230 " +
            "C68,180 88,120 110,84 C126,58 154,46 200,46 Z";
        private const string PadLT = "M146,28 C160,16 178,12 200,12 L242,12 C249,12 249,26 242,26 L202,26 C186,26 172,30 162,36 C155,41 142,35 146,28 Z";
        private const string PadLB = "M116,66 C132,44 158,34 196,32 L252,32 C259,32 259,46 252,46 L198,46 C168,48 146,56 132,72 C126,79 112,74 116,66 Z";

        private static readonly (GamepadInputId Id, string Glyph, string Data, double Lx, double Ly, double Fs, Color? Face, string? Ring)[] PadParts =
        {
            (GamepadInputId.LT, "LT", PadLT, 214, 19, 10, null, null),
            (GamepadInputId.RT, "RT", Mirror(PadLT, 640), 426, 19, 10, null, null),
            (GamepadInputId.LB, "LB", PadLB, 214, 39, 10, null, null),
            (GamepadInputId.RB, "RB", Mirror(PadLB, 640), 426, 39, 10, null, null),
            (GamepadInputId.A, "A", Circle(470, 137, 13.5), 470, 137, 14, C(0x7B, 0xD0, 0x7F), null),
            (GamepadInputId.B, "B", Circle(497, 110, 13.5), 497, 110, 14, C(0xEF, 0x7A, 0x72), null),
            (GamepadInputId.X, "X", Circle(443, 110, 13.5), 443, 110, 14, C(0x78, 0xA8, 0xEF), null),
            (GamepadInputId.Y, "Y", Circle(470, 83, 13.5), 470, 83, 14, C(0xEC, 0xD0, 0x6A), null),
            (GamepadInputId.DPadUp, "▲", "M230,165 L230,149 Q230,145 234,145 L246,145 Q250,145 250,149 L250,165 L240,175 Z", 240, 155, 9, null, null),
            (GamepadInputId.DPadDown, "▼", "M230,185 L240,175 L250,185 L250,201 Q250,205 246,205 L234,205 Q230,205 230,201 Z", 240, 195, 9, null, null),
            (GamepadInputId.DPadLeft, "◀", "M230,165 L240,175 L230,185 L214,185 Q210,185 210,181 L210,169 Q210,165 214,165 Z", 220, 175, 9, null, null),
            (GamepadInputId.DPadRight, "▶", "M250,165 L266,165 Q270,165 270,169 L270,181 Q270,185 266,185 L250,185 L240,175 Z", 260, 175, 9, null, null),
            (GamepadInputId.LS, "LS", Circle(170, 110, 25), 170, 110, 12, null, Circle(170, 110, 17)),
            (GamepadInputId.RS, "RS", Circle(400, 175, 25), 400, 175, 12, null, Circle(400, 175, 17)),
        };

        private static Canvas Pad(GamepadInputId? selected, ISet<GamepadInputId> mapped, string? key)
        {
            var root = new Canvas { Width = 640, Height = 300 };
            Add(root, Shape(PadBody, Vertical(C(0x30, 0x3A, 0x35), C(0x1E, 0x25, 0x21), C(0x14, 0x19, 0x16)), Stroke(C(0x3F, 0x4B, 0x45)), 2));
            Add(root, Shape("M204,51 L436,51", null, new SolidColorBrush(C(255, 255, 255, 0x14)), 2));
            Add(root, Shape("M70,236 C66,262 74,280 92,284 M570,236 C574,262 566,280 548,284", null, new SolidColorBrush(C(0, 0, 0, 0x59)), 2));
            var well = Radial(C(0x0A, 0x0D, 0x0B), C(0x16, 0x1C, 0x19));
            Add(root, Shape(Circle(170, 110, 34), well, Stroke(C(0x36, 0x42, 0x3C)), 1.5));
            Add(root, Shape(Circle(400, 175, 34), well, Stroke(C(0x36, 0x42, 0x3C)), 1.5));
            Add(root, Shape(Circle(240, 175, 38), Fill(C(0x17, 0x1D, 0x1A)), Stroke(C(0x2C, 0x35, 0x31)), 1.2));
            Add(root, Shape(Circle(470, 110, 42), Fill(C(0x17, 0x1D, 0x1A)), Stroke(C(0x2C, 0x35, 0x31)), 1.2));
            var fixedFill = Fill(C(0x1A, 0x20, 0x1D)); var fixedLine = Stroke(C(0x3D, 0x48, 0x43)); var icon = Stroke(C(0x6F, 0x7B, 0x75));
            Add(root, Shape(Circle(320, 80, 15), fixedFill, fixedLine, 1.5));
            Add(root, Shape(Circle(320, 80, 7), null, icon, 1.5));
            Add(root, Shape(Circle(280, 112, 8), fixedFill, fixedLine, 1.4));
            Add(root, Shape("M276.5,109 L281,109 L281,113.5 L276.5,113.5 Z M279,111 L283.5,111 L283.5,115.5", null, icon, 1));
            Add(root, Shape(Circle(360, 112, 8), fixedFill, fixedLine, 1.4));
            Add(root, Shape("M356.5,109.5 L363.5,109.5 M356.5,112 L363.5,112 M356.5,114.5 L363.5,114.5", null, icon, 1));
            Add(root, Rect(313, 128, 14, 9, 4.5, fixedFill, fixedLine, 1.3));
            Add(root, Shape(Circle(240, 175, 5), Fill(C(0x22, 0x2A, 0x26))));

            foreach (var p in PadParts)
                AddPart(root, p.Id, p.Glyph, p.Data, p.Ring, p.Lx, p.Ly, p.Fs, p.Face, selected, mapped, 1.6, 9, 1.5);

            if (selected.HasValue)
            {
                var box = new Grid { Width = 220, Height = 50, Children = { KeyCap(key, 26, 60, 44) } };
                Canvas.SetLeft(box, 210); Canvas.SetTop(box, 236);
                root.Children.Add(box);
            }
            return root;
        }

        // ------------------------------------------------------------------ helpers

        private static void AddPart(Canvas root, GamepadInputId id, string glyph, string data, string? ring, double lx, double ly, double fs,
            Color? face, GamepadInputId? selected, ISet<GamepadInputId> mapped, double sw, double halo, double ringWidth)
        {
            bool on = id == selected, isMapped = mapped.Contains(id);
            if (on) Add(root, Shape(data, null, new SolidColorBrush(C(0x84, 0xE0, 0x8C, 0x59)), halo, round: true));
            Add(root, Shape(data,
                Fill(on ? Accent : isMapped ? C(0x32, 0x3D, 0x38) : C(0x22, 0x2A, 0x26)),
                Stroke(on ? Accent : isMapped ? C(0x86, 0x94, 0x8C) : C(0x4A, 0x56, 0x50)), sw));
            if (ring != null) Add(root, Shape(ring, null, new SolidColorBrush(on ? C(0x0B, 0x1A, 0x0C, 0x59) : C(0, 0, 0, 0x66)), ringWidth));
            var label = new TextBlock
            {
                Text = glyph, FontSize = fs, FontWeight = FontWeights.Bold, Width = fs * 4, TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(on ? AccentDark : face ?? (isMapped ? C(0xE6, 0xEB, 0xE8) : C(0x8A, 0x94, 0x8E))),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(label, lx - fs * 2);
            Canvas.SetTop(label, ly - fs * 0.68);
            root.Children.Add(label);
        }

        internal static Border KeyCap(string? key, double fontSize, double minWidth, double height) => new()
        {
            MinWidth = minWidth, Height = height,
            Padding = new Thickness(fontSize * 0.55, 0, fontSize * 0.55, 0),
            CornerRadius = new CornerRadius(height * 0.18),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(C(255, 255, 255, 0x1A)),
            BorderBrush = new SolidColorBrush(key != null ? Accent : C(0xA3, 0xAB, 0xA6)),
            BorderThickness = new Thickness(Math.Max(2, fontSize / 16)),
            Child = new TextBlock
            {
                Text = key ?? "Unmapped", FontSize = fontSize, FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(key != null ? Accent : C(0xA3, 0xAB, 0xA6)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };

        internal static Path Shape(string data, Brush? fill, Brush? stroke = null, double thickness = 0, bool round = false)
        {
            var path = (Path)XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' />");
            path.Fill = fill;
            if (stroke != null) { path.Stroke = stroke; path.StrokeThickness = thickness; path.StrokeLineJoin = PenLineJoin.Round; }
            if (round) { path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round; }
            path.IsHitTestVisible = false;
            return path;
        }

        internal static Path Rect(double x, double y, double w, double h, double r, Brush fill, Brush? stroke = null, double thickness = 0) =>
            Shape(Inv($"M{x + r},{y} L{x + w - r},{y} Q{x + w},{y} {x + w},{y + r} L{x + w},{y + h - r} Q{x + w},{y + h} {x + w - r},{y + h} ") +
                  Inv($"L{x + r},{y + h} Q{x},{y + h} {x},{y + h - r} L{x},{y + r} Q{x},{y} {x + r},{y} Z"), fill, stroke, thickness);

        internal static string Circle(double cx, double cy, double r) =>
            Inv($"M{cx - r},{cy} A{r},{r} 0 1 0 {cx + r},{cy} A{r},{r} 0 1 0 {cx - r},{cy} Z");

        /// <summary>Mirrors an absolute M/L/C/Q path left to right.</summary>
        internal static string Mirror(string data, double width)
        {
            int n = 0;
            return Regex.Replace(data, @"-?\d+(\.\d+)?", m =>
                n++ % 2 == 0 ? (width - double.Parse(m.Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) : m.Value);
        }

        internal static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        internal static void Add(Canvas canvas, UIElement element) => canvas.Children.Add(element);
        internal static Color C(byte r, byte g, byte b, byte a = 255) => ColorHelper.FromArgb(a, r, g, b);
        internal static SolidColorBrush Fill(Color c) => new(c);
        internal static SolidColorBrush Stroke(Color c) => new(c);

        private static LinearGradientBrush Vertical(params Color[] stops)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i < stops.Length; i++) brush.GradientStops.Add(new GradientStop { Color = stops[i], Offset = (double)i / (stops.Length - 1) });
            return brush;
        }

        private static RadialGradientBrush Radial(Color inner, Color outer) => new()
        {
            GradientStops = { new GradientStop { Color = inner, Offset = 0 }, new GradientStop { Color = outer, Offset = 1 } },
        };
    }
}
