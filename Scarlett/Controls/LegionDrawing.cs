using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Windows.UI;
using static Scarlett.Controls.ControllerMapPreview;

namespace Scarlett.Controls
{
    /// <summary>
    /// Line drawings of the Lenovo Legion Go models, for setup and Controller settings: a front view, and a top view
    /// for the bumpers and triggers. They are Scarlett's own drawings (Lenovo's product pictures can't be shipped with
    /// the app), laid out after the front and top views in Lenovo's user guides:
    ///   Legion Go     https://download.lenovo.com/pccbbs/pubs/legion_go_8apu1/user_guide/en/index.html
    ///   Legion Go 2   https://download.lenovo.com/pccbbs/pubs/legion_go_8/user_guide/en/index.html
    ///   Legion Go S   https://download.lenovo.com/pccbbs/pubs/legion_go_s_8arp1/user_guide/en/go_s_win.html
    /// Every view is drawn on an 800 × 350 canvas, the size of the Ally pictures they stand in for.
    /// </summary>
    internal static class LegionDrawing
    {
        internal const double Width = 800, Height = 350;
        private const double TopViewOffset = 75; // the top views are drawn 200 high

        private static readonly Color Line = C(0xB8, 0xC4, 0xBD), Detail = C(0x6F, 0x7B, 0x75), Body = C(0x12, 0x17, 0x14),
            Glass = C(0x0A, 0x0D, 0x0B), Idle = C(0x1A, 0x20, 0x1D), Mapped = C(0x32, 0x3D, 0x38), Bright = C(0xE6, 0xEB, 0xE8);
        private static readonly ISet<GamepadInputId> NoneMapped = new HashSet<GamepadInputId>();

        // Keyed by LegionModel.Id, which is also the device profile's id.
        private static readonly Dictionary<string, (Action<Pen> Front, Action<Pen> Top)> Models = new()
        {
            ["legion-go"] = (GoFront, GoTop),
            ["legion-go-2"] = (Go2Front, Go2Top),
            ["legion-go-s"] = (GoSFront, GoSTop),
        };

        internal static bool Has(string? profileId) => profileId != null && Models.ContainsKey(profileId);

        /// <summary>
        /// The front of the device, or null when it isn't a Legion Go. <paramref name="thumbnail"/> keeps only the
        /// outline, with lines heavy enough to survive being shown a few dozen pixels high.
        /// </summary>
        internal static FrameworkElement? Front(string? profileId, bool thumbnail = false)
        {
            if (profileId == null || !Models.TryGetValue(profileId, out var model)) return null;
            var canvas = new Canvas { Width = Width, Height = Height, IsHitTestVisible = false };
            model.Front(new Pen(canvas, null, NoneMapped, thumbnail));
            return canvas;
        }

        /// <summary>
        /// The device with one button picked out and what it sends, as Controller settings shows it: the top view for
        /// bumpers and triggers, the front otherwise. Null when the profile isn't a Legion Go.
        /// </summary>
        internal static FrameworkElement? Create(string? profileId, GamepadInputId? selected, ISet<GamepadInputId> mapped,
            string? buttonName, string? key)
        {
            if (profileId == null || !Models.TryGetValue(profileId, out var model)) return null;
            bool top = selected is GamepadInputId.LB or GamepadInputId.RB or GamepadInputId.LT or GamepadInputId.RT;
            var view = new Canvas { Width = Width, Height = Height, IsHitTestVisible = false };
            if (top)
            {
                var raised = new Canvas { Width = Width, Height = Height - TopViewOffset };
                Canvas.SetTop(raised, TopViewOffset);
                view.Children.Add(raised);
                model.Top(new Pen(raised, selected, mapped, false));
            }
            else model.Front(new Pen(view, selected, mapped, false));
            if (selected is not { } input) return view;

            var content = new StackPanel { Width = Width, Spacing = 10 };
            content.Children.Add(view);
            content.Children.Add(new TextBlock
            {
                Text = buttonName ?? input.ToString(), FontSize = 23, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            content.Children.Add(KeyCap(key, 28, 72, 46));
            return content;
        }

        // ------------------------------------------------------------------ Legion Go

        private static void GoFront(Pen p)
        {
            p.Shell("M146.7,23 L92,23 C62,23 41,42 41,70 L44,204 L65,298 C68,310 76,316 88,318 L146.7,331 Z", both: true);
            p.Shell(Box(146.7, 20, 506.6, 311, 6));
            p.Screen(Box(170.7, 33, 458.6, 284, 3));
            p.SmallPair(120, 51, 45, 20, 9);                // Legion L, Legion R
            p.Stick(GamepadInputId.LS, "LS", 74, 87, 28, 21);
            p.DPad(109, 146, 8.5, 27);
            p.Small(109, 217, 0, 24, 8);                    // Menu
            p.Small(109, 252, 0, 24, 8);                    // View
            p.Face(716, 85, 20, 9.5, 36);
            p.Stick(GamepadInputId.RS, "RS", 684, 147, 28, 21);
            p.Fixed(Box(657, 187, 70, 70, 5));              // touchpad
        }

        private static void GoTop(Pen p)
        {
            const string trigger = "M46,112 C44,84 66,50 96,50 C124,50 146,72 149,100 L149,112 Z";
            const string bumper = "M44,112 L149,112 L149,138 L54,138 Q44,138 44,128 Z";
            p.StickEnds(80, 138);
            p.Shoulders(trigger, bumper, 97, 84, 97, 125);
            p.Shell(Box(149, 97, 502, 41, 4));
            p.Fixed(Circle(187, 126, 6)); p.Fixed(Circle(214, 126, 6));   // volume
            p.Small(257, 127, 0, 20, 8);                                  // USB-C
            p.Mark("M300,127 L328,127");                                  // microSD
            p.Slots(436, 105, 46, 9, 2, 2, 5);
            p.Dots(560, 104, 0, 5, 2);
            p.Hole(576, 127, 3.5);                                        // audio
            p.Fixed(Circle(610, 124, 9));                                 // power
        }

        // ------------------------------------------------------------------ Legion Go 2

        private static void Go2Front(Pen p)
        {
            p.Shell("M175,26 L152,22 C128,26 106,40 92,56 C80,68 74,80 74,96 L76,200 C76,236 84,262 100,284 C116,306 140,322 175,327 Z", both: true);
            p.Shell("M181,25 L619,25 Q628,25 628,34 L628,310 Q628,327 611,327 L189,327 Q172,327 172,310 L172,34 Q172,25 181,25 Z");
            p.Screen(Box(190, 37, 420, 280, 5));
            p.SmallPair(160, 51, -58, 17, 8);               // Legion L, Legion R
            p.SmallPair(157, 77, -58, 15, 7.5);             // View, Menu
            p.Stick(GamepadInputId.LS, "LS", 116.5, 92.5, 30, 23);
            p.DPad(134.5, 155.5, 7.5, 22, 29);
            p.Small(137.5, 211, 0, 19, 7.5);                // desktop
            p.Small(137.5, 239.5, 0, 19, 7.5);              // switch window
            p.Face(683.5, 94, 20, 9.5, 35);
            p.Stick(GamepadInputId.RS, "RS", 664, 155.5, 30, 23);
            p.Fixed(Box(636, 192, 54, 54, 7));              // touchpad
            p.Fixed(Box(722, 106, 6, 30, 3)); p.Fixed(Box(722, 160, 6, 30, 3)); // side buttons
        }

        private static void Go2Top(Pen p)
        {
            const string trigger = "M45,128 C42.6,88.6 65.7,52.6 91.4,50 C117,54 137.7,75.7 142.9,96.3 Z";
            const string bumper = "M45,133.6 L142.9,101.4 L149.3,153 L56,153 Q45,153 45,142 Z";
            p.StickEnds(92, 153);
            p.Shoulders(trigger, bumper, 96, 90, 104, 135);
            p.Shell(Box(149.3, 95, 501.4, 58, 5));
            p.Dots(178, 124, 0, 11, 3);
            p.Fixed(Circle(280, 123, 14)); p.Ring(280, 123, 8);           // power, fingerprint
            p.Slots(306, 103, 54, 19, 3, 2, 6);
            p.Small(507, 137, 0, 20, 8);                                  // USB-C
            p.Small(566, 107, 0, 30, 10); p.Small(600, 107, 0, 30, 10);   // volume
            p.Dots(545, 124, 0, 11, 3);
        }

        // ------------------------------------------------------------------ Legion Go S

        private static void GoSFront(Pen p)
        {
            p.Shell("M164,24 L636,24 C690,24 722,30 736,44 C752,70 760,120 760,170 C760,220 754,270 745,296 C736,320 716,328 676,328 " +
                    "L124,328 C84,328 64,320 55,296 C46,270 40,220 40,170 C40,120 48,70 64,44 C78,30 110,24 164,24 Z");
            p.Screen(Box(183, 26, 434, 293, 8), outer: true);
            p.Mark(Box(191, 36, 418, 271, 3), 1.2);
            p.Stick(GamepadInputId.LS, "LS", 115, 96, 29, 22);
            p.SmallPair(167, 53, -35, 18, 8.5);             // Legion L, Menu
            p.SmallPair(167, 79, -35, 18, 8.5);             // View, Legion R
            p.DPad(134.5, 166, 8, 24, 32);
            p.Dots(120, 262, 4, 6, 4);
            p.Face(687, 96, 23, 11);
            p.Stick(GamepadInputId.RS, "RS", 651.5, 166, 29, 22);
            p.Fixed(Box(638.5, 209, 26, 26, 4));            // touchpad
            p.Dots(636, 262, -4, 6, 4);
        }

        private static void GoSTop(Pen p)
        {
            const string trigger = "M78,88 C84,66 96,56 107,56 C123,60 139,80 147,98 L147,106 L80,109 Z";
            const string bumper = "M80,115 L150,112 L155,146 L94,148 C83,144 78,131 80,115 Z";
            p.StickEnds(105, 150);
            p.Shell("M154,95.5 L646,95.5 C652,77 674,53 700,50 C730,53 754,77 760,111 C760,136 749,150 733,150 " +
                    "L67,150 C51,150 40,136 40,111 C46,77 70,53 100,50 C126,53 148,77 154,95.5 Z");
            p.Shoulders(trigger, bumper, 110, 86, 116, 131);
            p.Screen(Box(166, 102, 468, 42, 4));
            p.Slots(184, 108, 50, 9, 3, 2, 6);
            p.Small(395, 130, 0, 20, 8); p.Small(428, 130, 0, 20, 8);     // USB-C
            p.Hole(468, 130, 3.5);                                        // audio
            p.Fixed(Circle(518, 130, 7)); p.Fixed(Circle(546, 130, 7));   // volume
            p.Fixed(Circle(590, 128, 10)); p.Ring(590, 128, 5.5);         // power
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Draws onto one canvas, lighting up the selected and mapped buttons.</summary>
        private sealed class Pen(Canvas canvas, GamepadInputId? selected, ISet<GamepadInputId> mapped, bool thumbnail)
        {
            /// <summary>The device's body: one outline, or with <paramref name="both"/> a left controller and its mirror image.</summary>
            public void Shell(string data, bool both = false)
            {
                Draw(data, Body, Line, thumbnail ? 9 : 2);
                if (both) Draw(Mirror(data, Width), Body, Line, thumbnail ? 9 : 2);
            }

            public void Screen(string data, bool outer = false) =>
                Draw(data, Glass, outer ? Line : Detail, thumbnail ? 6 : outer ? 1.6 : 1.5);

            /// <summary>A control that can't be mapped: the Legion buttons, View, Menu, the touchpad.</summary>
            public void Fixed(string data) { if (!thumbnail) Draw(data, Idle, Detail, 1.4); }

            public void Mark(string data, double width = 2) { if (!thumbnail) Draw(data, null, Detail, width); }
            public void Ring(double cx, double cy, double r) => Mark(Circle(cx, cy, r), 1.2);
            public void Hole(double cx, double cy, double r) { if (!thumbnail) Draw(Circle(cx, cy, r), Glass, Detail, 1.2); }
            public void Small(double cx, double cy, double angle, double w, double h) => Fixed(Pill(cx, cy, w, h, angle));

            public void SmallPair(double cx, double cy, double angle, double w, double h)
            {
                Small(cx, cy, angle, w, h);
                Small(Width - cx, cy, -angle, w, h);
            }

            public void Part(GamepadInputId id, string data, string? label = null, double lx = 0, double ly = 0, double fontSize = 10)
            {
                if (thumbnail) return;
                bool on = id == selected, isMapped = mapped.Contains(id);
                if (on) Add(canvas, ControllerMapPreview.Shape(data, null, new SolidColorBrush(C(0x84, 0xE0, 0x8C, 0x59)), 9, round: true));
                Draw(data, on ? Accent : isMapped ? Mapped : Idle, on ? Accent : isMapped ? Bright : Line, 1.6);
                if (label == null) return;
                var text = new TextBlock
                {
                    Text = label, FontSize = fontSize, FontWeight = FontWeights.Bold, Width = fontSize * 4,
                    TextAlignment = TextAlignment.Center, IsHitTestVisible = false,
                    Foreground = new SolidColorBrush(on ? AccentDark : isMapped ? Bright : C(0x8A, 0x94, 0x8E)),
                };
                Canvas.SetLeft(text, lx - fontSize * 2);
                Canvas.SetTop(text, ly - fontSize * 0.68);
                canvas.Children.Add(text);
            }

            public void Stick(GamepadInputId id, string label, double cx, double cy, double well, double cap)
            {
                if (thumbnail) { Draw(Circle(cx, cy, cap), Line, null, 0); return; }
                Draw(Circle(cx, cy, well), Glass, Detail, 1.5);
                Part(id, Circle(cx, cy, cap), label, cx, cy, 11);
                Draw(Circle(cx, cy, cap * 0.68), null, id == selected ? C(0x0B, 0x1A, 0x0C, 0x59) : Detail, 1.2);
            }

            /// <param name="disc">Radius of the round plate under the cross, where the model has one.</param>
            public void DPad(double cx, double cy, double halfWidth, double length, double disc = 0)
            {
                if (thumbnail) return;
                if (disc > 0) Draw(Circle(cx, cy, disc), Glass, Detail, 1.5);
                Part(GamepadInputId.DPadUp, Arm(cx, cy, halfWidth, length, 0));
                Part(GamepadInputId.DPadRight, Arm(cx, cy, halfWidth, length, 1));
                Part(GamepadInputId.DPadDown, Arm(cx, cy, halfWidth, length, 2));
                Part(GamepadInputId.DPadLeft, Arm(cx, cy, halfWidth, length, 3));
            }

            public void Face(double cx, double cy, double gap, double r, double ring = 0)
            {
                if (ring > 0) Ring(cx, cy, ring);
                Part(GamepadInputId.Y, Circle(cx, cy - gap, r), "Y", cx, cy - gap, r * 1.1);
                Part(GamepadInputId.A, Circle(cx, cy + gap, r), "A", cx, cy + gap, r * 1.1);
                Part(GamepadInputId.X, Circle(cx - gap, cy, r), "X", cx - gap, cy, r * 1.1);
                Part(GamepadInputId.B, Circle(cx + gap, cy, r), "B", cx + gap, cy, r * 1.1);
            }

            /// <summary>Both triggers and bumpers of a top view, from the left one's shapes.</summary>
            public void Shoulders(string trigger, string bumper, double tx, double ty, double bx, double by)
            {
                Part(GamepadInputId.LT, trigger, "LT", tx, ty, 12);
                Part(GamepadInputId.RT, Mirror(trigger, Width), "RT", Width - tx, ty, 12);
                Part(GamepadInputId.LB, bumper, "LB", bx, by, 11);
                Part(GamepadInputId.RB, Mirror(bumper, Width), "RB", Width - bx, by, 11);
            }

            /// <summary>The two sticks seen end on, below the front edge of a top view.</summary>
            public void StickEnds(double x, double y)
            {
                string end = Inv($"M{x - 5},{y} L{x - 5},{y + 9} L{x - 13},{y + 9} L{x - 13},{y + 15} L{x + 13},{y + 15} L{x + 13},{y + 9} L{x + 5},{y + 9} L{x + 5},{y}");
                Draw(end, Body, Detail, 1.4);
                Draw(Mirror(end, Width), Body, Detail, 1.4);
            }

            /// <summary>A speaker grille: rows of dots, each row shifted by <paramref name="slant"/>.</summary>
            public void Dots(double x, double y, double slant, int columns, int rows)
            {
                if (thumbnail) return;
                var data = new StringBuilder();
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                        data.Append(Circle(x + column * 6.5 + row * slant, y + row * 6.5, 1.3));
                Draw(data.ToString(), Detail, null, 0);
            }

            /// <summary>Air vents: a grid of slots.</summary>
            public void Slots(double x, double y, double w, double h, int columns, int rows, double gap)
            {
                if (thumbnail) return;
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                        Draw(Box(x + column * (w + gap), y + row * (h + gap), w, h, h / 2), Glass, Detail, 1.2);
            }

            private void Draw(string data, Color? fill, Color? stroke, double width) =>
                Add(canvas, ControllerMapPreview.Shape(data, fill is { } f ? new SolidColorBrush(f) : null,
                    stroke is { } s ? new SolidColorBrush(s) : null, width, round: true));
        }

        // ------------------------------------------------------------------ path data

        private static string Box(double x, double y, double w, double h, double r) =>
            Inv($"M{x + r},{y} L{x + w - r},{y} Q{x + w},{y} {x + w},{y + r} L{x + w},{y + h - r} Q{x + w},{y + h} {x + w - r},{y + h} ") +
            Inv($"L{x + r},{y + h} Q{x},{y + h} {x},{y + h - r} L{x},{y + r} Q{x},{y} {x + r},{y} Z");

        /// <summary>A rounded bar centred on a point and turned by <paramref name="angle"/> degrees.</summary>
        private static string Pill(double cx, double cy, double w, double h, double angle)
        {
            double t = angle * Math.PI / 180, ux = Math.Cos(t), uy = Math.Sin(t), nx = -uy, ny = ux;
            double d = (w - h) / 2, r = h / 2;
            double ax = cx - ux * d, ay = cy - uy * d, bx = cx + ux * d, by = cy + uy * d;
            static string P(double x, double y) => string.Create(CultureInfo.InvariantCulture, $"{x:0.#},{y:0.#}");
            return Inv($"M{P(ax + nx * r, ay + ny * r)} L{P(bx + nx * r, by + ny * r)} A{r},{r} 0 0 0 {P(bx - nx * r, by - ny * r)} ") +
                   Inv($"L{P(ax - nx * r, ay - ny * r)} A{r},{r} 0 0 0 {P(ax + nx * r, ay + ny * r)} Z");
        }

        /// <summary>One arm of a D-pad, pointed at the centre: up, turned clockwise by <paramref name="quarter"/> quarter turns.</summary>
        private static string Arm(double cx, double cy, double w, double length, int quarter)
        {
            string P(double x, double y)
            {
                var (tx, ty) = quarter switch { 0 => (x, y), 1 => (-y, x), 2 => (-x, -y), _ => (y, -x) };
                return string.Create(CultureInfo.InvariantCulture, $"{cx + tx},{cy + ty}");
            }
            const double r = 3;
            return $"M{P(-w, -w)} L{P(-w, -length + r)} Q{P(-w, -length)} {P(-w + r, -length)} L{P(w - r, -length)} " +
                   $"Q{P(w, -length)} {P(w, -length + r)} L{P(w, -w)} L{P(0, 0)} Z";
        }
    }
}
