using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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
        public enum Device { Ally, Pad }

        private static readonly Color Accent = C(0x84, 0xE0, 0x8C);
        private static readonly Color AccentDark = C(0x0B, 0x1A, 0x0C);

        private static string? _lastSeen;

        /// <summary>
        /// External controller = any real controller not made by ASUS (the Ally's own pad is 0B05:1B4C).
        /// Virtual pads (Steam Input, Xbox 360 emulators) are ignored.
        /// </summary>
        public static Device Detect()
        {
            var device = Device.Ally;
            try
            {
                var seen = new List<string>();
                foreach (var c in RawGameController.RawGameControllers)
                {
                    ushort vid = c.HardwareVendorId, pid = c.HardwareProductId;
                    seen.Add($"{vid:X4}:{pid:X4}{(c.IsWireless ? " wireless" : "")} {c.DisplayName}");
                    bool builtIn = vid == 0x0B05;
                    bool virtualPad = vid == 0x28DE || (vid == 0x045E && pid == 0x028E);
                    if (!builtIn && !virtualPad) device = Device.Pad;   // the Ally's own pad reports itself as wireless
                }
                string line = string.Join(", ", seen);
                if (line != _lastSeen)
                {
                    _lastSeen = line;
                    Scarlett.Services.DebugLogger.Log($"[Controller] connected: {line} -> {device}");
                }
            }
            catch { }
            return device;
        }

        public static string DeviceName(Device device) => device == Device.Ally ? "ROG Xbox Ally X" : "Wireless controller";

        /// <param name="selected">The button to light up.</param>
        /// <param name="buttonName">Shown on the screen above the key.</param>
        /// <param name="key">The key the button sends, or null when unmapped.</param>
        /// <param name="mapped">Which buttons send a key (drawn brighter).</param>
        public static FrameworkElement Create(Device device, GamepadInputId? selected, string buttonName, string? key,
            ISet<GamepadInputId> mapped)
        {
            FrameworkElement model = device == Device.Ally
                ? AllyModelPreview.Create(selected, mapped, buttonName, key, () => Ally(selected, mapped, buttonName, key))
                : Pad(selected, mapped, key);
            return new Viewbox { Child = model, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, MaxHeight = 300 };
        }

        // ------------------------------------------------------------------ ROG Xbox Ally X

        private const string AllyBody =
            "M700,14 L255,14 C240,4 215,2 190,4 L110,12 C70,18 46,40 34,78 C16,140 4,220 4,300 C4,390 24,470 60,530 " +
            "C82,566 108,586 150,587 C196,588 226,578 248,566 C262,560 276,565 292,565 L1108,565 C1124,565 1138,560 1152,566 " +
            "C1174,578 1204,588 1250,587 C1292,586 1318,566 1340,530 C1376,470 1396,390 1396,300 C1396,220 1384,140 1366,78 " +
            "C1354,40 1330,18 1290,12 L1210,4 C1185,2 1160,4 1145,14 Z";
        private const string AllyGripShade =
            "M4,300 C4,390 24,470 60,530 C82,566 108,586 150,587 C196,588 226,578 248,566 C262,560 276,565 292,565 L292,300 Z";
        private const string AllyLT = "M92,-6 C110,-20 136,-26 170,-26 L226,-26 C234,-26 234,-10 226,-10 L172,-10 C144,-10 122,-6 106,4 C98,10 86,2 92,-6 Z";
        private const string AllyLB = "M58,44 C76,20 108,6 150,4 L238,0 C248,0 250,18 240,18 L154,22 C118,24 94,36 80,54 C72,64 52,56 58,44 Z";

        private static readonly (GamepadInputId Id, string Glyph, string Data, double Lx, double Ly, double Fs, Color? Face, string? Ring)[] AllyParts =
        {
            (GamepadInputId.LT, "LT", AllyLT, 186, -18, 15, null, null),
            (GamepadInputId.RT, "RT", Mirror(AllyLT, 1400), 1214, -18, 15, null, null),
            (GamepadInputId.LB, "LB", AllyLB, 172, 11, 14, null, null),
            (GamepadInputId.RB, "RB", Mirror(AllyLB, 1400), 1228, 11, 14, null, null),
            (GamepadInputId.A, "A", Circle(1270, 178, 24), 1270, 178, 24, C(0x7B, 0xD0, 0x7F), null),
            (GamepadInputId.B, "B", Circle(1318, 130, 24), 1318, 130, 24, C(0xEF, 0x7A, 0x72), null),
            (GamepadInputId.X, "X", Circle(1222, 130, 24), 1222, 130, 24, C(0x78, 0xA8, 0xEF), null),
            (GamepadInputId.Y, "Y", Circle(1270, 82, 24), 1270, 82, 24, C(0xEC, 0xD0, 0x6A), null),
            (GamepadInputId.DPadUp, "▲", "M205,241 L205,220 Q205,212 213,212 L231,212 Q239,212 239,220 L239,241 L222,258 Z", 222, 227, 13, null, null),
            (GamepadInputId.DPadDown, "▼", "M205,275 L222,258 L239,275 L239,296 Q239,304 231,304 L213,304 Q205,304 205,296 Z", 222, 289, 13, null, null),
            (GamepadInputId.DPadLeft, "◀", "M205,241 L222,258 L205,275 L184,275 Q176,275 176,267 L176,249 Q176,241 184,241 Z", 191, 258, 13, null, null),
            (GamepadInputId.DPadRight, "▶", "M239,241 L260,241 Q268,241 268,249 L268,267 Q268,275 260,275 L239,275 L222,258 Z", 253, 258, 13, null, null),
            (GamepadInputId.LS, "LS", Circle(113, 163, 38), 113, 163, 20, null, Circle(113, 163, 27)),
            (GamepadInputId.RS, "RS", Circle(1186, 245, 38), 1186, 245, 20, null, Circle(1186, 245, 27)),
            // back buttons sit behind the grips; drawn as tabs below them
            (GamepadInputId.BackLeft, "Back", "M108,596 L194,596 Q204,596 204,606 L204,618 Q204,628 194,628 L108,628 Q98,628 98,618 L98,606 Q98,596 108,596 Z", 151, 612, 16, null, null),
            (GamepadInputId.BackRight, "Back", "M1206,596 L1292,596 Q1302,596 1302,606 L1302,618 Q1302,628 1292,628 L1206,628 Q1196,628 1196,618 L1196,606 Q1196,596 1206,596 Z", 1249, 612, 16, null, null),
        };

        private static Canvas Ally(GamepadInputId? selected, ISet<GamepadInputId> mapped, string buttonName, string? key)
        {
            const double top = 34;   // room above the body for the triggers
            var canvas = new Canvas { Width = 1400, Height = 632 + top };
            var root = new Canvas { RenderTransform = new TranslateTransform { Y = top } };
            canvas.Children.Add(root);

            // body, grip shading, top-edge buttons
            Add(root, Shape("M492,4 L544,4 L544,18 L492,18 Z", Fill(C(0x22, 0x29, 0x26))));
            Add(root, Shape("M560,4 L604,4 L604,18 L560,18 Z", Fill(C(0x22, 0x29, 0x26))));
            Add(root, Shape(AllyBody, Vertical(C(0x2D, 0x34, 0x31), C(0x1C, 0x22, 0x1F), C(0x12, 0x16, 0x14)), Stroke(C(0x3F, 0x4A, 0x45)), 3));
            Add(root, Shape(AllyGripShade, Vertical(C(0, 0, 0, 0), C(0, 0, 0, 0x66))));
            Add(root, Shape(Mirror(AllyGripShade, 1400), Vertical(C(0, 0, 0, 0), C(0, 0, 0, 0x66))));
            Add(root, Shape("M60,18 L1340,18", null, new SolidColorBrush(C(255, 255, 255, 0x12)), 3));
            Add(root, Shape("M40,420 C56,486 84,540 128,566 M1360,420 C1344,486 1316,540 1272,566", null, new SolidColorBrush(C(0, 0, 0, 0x66)), 4));

            // screen
            Add(root, Rect(290, 15, 820, 550, 14, Fill(C(0x0B, 0x0D, 0x0C))));
            Add(root, Rect(312, 65, 776, 440, 4, Vertical(C(0x15, 0x1B, 0x18), C(0x05, 0x06, 0x06))));

            // speaker grilles, LEDs
            var grille = new StringBuilder();
            foreach (int x0 in new[] { 208, 1134 })
                for (int r = 0; r < 14; r++)
                    for (int c = 0; c < 5; c++)
                        grille.Append(Inv($"M{x0 + 4 + c * 11},{368 + r * 10} l7,-5 "));
            Add(root, Shape(grille.ToString(), null, new SolidColorBrush(C(0, 0, 0, 0xA0)), 3.2, round: true));
            Add(root, Shape(Circle(270, 55, 3.5), Fill(C(0x3A, 0x42, 0x3E))));
            Add(root, Shape(Circle(1130, 55, 3.5), Fill(C(0x3A, 0x42, 0x3E))));

            // stick wells with their light rings, d-pad base
            Add(root, Shape(Circle(113, 163, 54), Radial(C(0x09, 0x0B, 0x0A), C(0x15, 0x1A, 0x17)),
                Diagonal(C(0xC2, 0x6B, 0xFF, 0xC0), C(0x3C, 0xC8, 0xF0, 0xC0)), 10));
            Add(root, Shape(Circle(1186, 245, 54), Radial(C(0x09, 0x0B, 0x0A), C(0x15, 0x1A, 0x17)),
                Diagonal(C(0x9B, 0xE1, 0x5D, 0xC0), C(0x36, 0xD2, 0x7A, 0xC0)), 10));
            Add(root, Shape(Circle(222, 258, 58), Fill(C(0x14, 0x19, 0x17)), Stroke(C(0x2E, 0x37, 0x33)), 3));
            Add(root, Shape(Circle(222, 258, 10), Fill(C(0x1F, 0x26, 0x23))));

            // buttons that can't be mapped: Xbox, Library, View, Command Center, Menu
            var fixedFill = Fill(C(0x1A, 0x20, 0x1D)); var fixedLine = Stroke(C(0x46, 0x51, 0x4B)); var icon = Stroke(C(0x8A, 0x94, 0x8E));
            Add(root, Shape("M213,96 L235,108 L235,132 L213,144 L191,132 L191,108 Z", fixedFill, fixedLine, 3));
            Add(root, Shape(Circle(213, 120, 11), null, icon, 2.5));
            Add(root, Shape("M207,114 L219,126 M219,114 L207,126", null, icon, 2.5, round: true));
            foreach (var (x, y) in new[] { (253, 73), (253, 125), (1117, 75), (1117, 125) })
                Add(root, Rect(x, y, 30, 40, 8, fixedFill, fixedLine, 3));
            Add(root, Shape("M261,97 L268,86 L275,97 M263,96 L263,102 L273,102 L273,96", null, icon, 2));
            Add(root, Shape("M261,140 L269,140 L269,148 L261,148 Z M265,144 L273,144 L273,152", null, icon, 2));
            Add(root, Shape("M1125,103 L1125,93 M1131,103 L1131,89 M1137,103 L1137,96", null, icon, 2.4, round: true));
            Add(root, Shape("M1125,138 L1137,138 M1125,145 L1137,145 M1125,152 L1137,152", null, icon, 2.2, round: true));

            foreach (var p in AllyParts)
                AddPart(root, p.Id, p.Glyph, p.Data, p.Ring, p.Lx, p.Ly, p.Fs, p.Face, selected, mapped, 3.5, 20, 3);

            // the screen shows the selected button and its key
            var screen = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            screen.Children.Add(new TextBlock { Text = buttonName, FontSize = 34, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(C(255, 255, 255, 0xC0)), HorizontalAlignment = HorizontalAlignment.Center });
            screen.Children.Add(KeyCap(key, 66, 132, 118));
            var screenBox = new Grid { Width = 776, Height = 440, Children = { screen } };
            Canvas.SetLeft(screenBox, 312); Canvas.SetTop(screenBox, 65);
            root.Children.Add(screenBox);
            return canvas;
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

            var cap = KeyCap(key, 26, 60, 44);
            var box = new Grid { Width = 220, Height = 50, Children = { cap } };
            Canvas.SetLeft(box, 210); Canvas.SetTop(box, 236);
            root.Children.Add(box);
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

        private static Path Shape(string data, Brush? fill, Brush? stroke = null, double thickness = 0, bool round = false)
        {
            var path = (Path)XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' />");
            path.Fill = fill;
            if (stroke != null) { path.Stroke = stroke; path.StrokeThickness = thickness; path.StrokeLineJoin = PenLineJoin.Round; }
            if (round) { path.StrokeStartLineCap = path.StrokeEndLineCap = PenLineCap.Round; }
            path.IsHitTestVisible = false;
            return path;
        }

        private static Path Rect(double x, double y, double w, double h, double r, Brush fill, Brush? stroke = null, double thickness = 0) =>
            Shape(Inv($"M{x + r},{y} L{x + w - r},{y} Q{x + w},{y} {x + w},{y + r} L{x + w},{y + h - r} Q{x + w},{y + h} {x + w - r},{y + h} ") +
                  Inv($"L{x + r},{y + h} Q{x},{y + h} {x},{y + h - r} L{x},{y + r} Q{x},{y} {x + r},{y} Z"), fill, stroke, thickness);

        private static string Circle(double cx, double cy, double r) =>
            Inv($"M{cx - r},{cy} A{r},{r} 0 1 0 {cx + r},{cy} A{r},{r} 0 1 0 {cx - r},{cy} Z");

        /// <summary>Mirrors an absolute M/L/C/Q path left to right.</summary>
        private static string Mirror(string data, double width)
        {
            int n = 0;
            return Regex.Replace(data, @"-?\d+(\.\d+)?", m =>
                n++ % 2 == 0 ? (width - double.Parse(m.Value, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture) : m.Value);
        }

        private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        private static void Add(Canvas canvas, UIElement element) => canvas.Children.Add(element);
        private static Color C(byte r, byte g, byte b, byte a = 255) => ColorHelper.FromArgb(a, r, g, b);
        private static SolidColorBrush Fill(Color c) => new(c);
        private static SolidColorBrush Stroke(Color c) => new(c);

        private static LinearGradientBrush Vertical(params Color[] stops)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i < stops.Length; i++) brush.GradientStops.Add(new GradientStop { Color = stops[i], Offset = (double)i / (stops.Length - 1) });
            return brush;
        }

        private static LinearGradientBrush Diagonal(Color a, Color b) => new()
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
            GradientStops = { new GradientStop { Color = a, Offset = 0 }, new GradientStop { Color = b, Offset = 1 } },
        };

        private static RadialGradientBrush Radial(Color inner, Color outer) => new()
        {
            GradientStops = { new GradientStop { Color = inner, Offset = 0 }, new GradientStop { Color = outer, Offset = 1 } },
        };
    }
}
