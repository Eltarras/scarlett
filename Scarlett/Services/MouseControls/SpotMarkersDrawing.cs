using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;

namespace Scarlett.Services.MouseControls
{
    /// <summary>The colours of the badges, from the theme (DesktopSpotMarkers).</summary>
    internal readonly record struct SpotColors(Color Badge, Color Line, Color Text, Color Edge);

    /// <summary>
    /// Draws saved spots over a game: a dot on each spot, a badge with the button's name beside it and an arrow from one to
    /// the other. A right click has a small mouse with its right button filled in. GDI+ only.
    /// </summary>
    internal static class SpotMarkersDrawing
    {
        public static Bitmap Render(IReadOnlyList<SpotMark> marks, int width, int height, float scale, string family, SpotColors colors)
        {
            var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var font = new Font(family, 14f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            float badgeHeight = 26 * scale, pad = 9 * scale, mouse = 9 * scale, mouseGap = 6 * scale, dot = 4.5f * scale;
            var sizes = marks.Select(m => g.MeasureString(m.Label, font, PointF.Empty, StringFormat.GenericTypographic)).ToList();
            var badges = SpotMarkers.Place(
                marks.Select((m, i) => (m.X, m.Y, Math.Max(badgeHeight, sizes[i].Width + pad * 2 + (m.RightClick ? mouse + mouseGap : 0)))).ToList(),
                width, height, badgeHeight, distance: 20 * scale, space: 5 * scale);

            using var edge = new SolidBrush(colors.Edge);
            using var line = new SolidBrush(colors.Line);
            // Arrows and dots first: a badge is never crossed by another's arrow. Each on a dark edge, to show on any picture.
            for (int i = 0; i < marks.Count; i++)
            {
                var (m, b) = (marks[i], badges[i]);
                Arrow(g, b.CenterX, b.CenterY, m.X, m.Y, dot + 3 * scale, scale, colors);
                g.FillEllipse(edge, m.X - dot - 1.5f * scale, m.Y - dot - 1.5f * scale, (dot + 1.5f * scale) * 2, (dot + 1.5f * scale) * 2);
                g.FillEllipse(line, m.X - dot, m.Y - dot, dot * 2, dot * 2);
            }
            using var fill = new SolidBrush(colors.Badge);
            using var outline = new Pen(colors.Line, 1.8f * scale);
            using var text = new SolidBrush(colors.Text);
            for (int i = 0; i < marks.Count; i++)
            {
                var b = badges[i];
                using (var shape = Round(b.Left, b.Top, b.Width, b.Height, b.Height / 2))
                {
                    g.FillPath(fill, shape);
                    g.DrawPath(outline, shape);
                }
                float content = sizes[i].Width + (marks[i].RightClick ? mouse + mouseGap : 0);
                float x = b.CenterX - content / 2;
                g.DrawString(marks[i].Label, font, text, x, b.CenterY - sizes[i].Height / 2, StringFormat.GenericTypographic);
                if (marks[i].RightClick) Mouse(g, x + sizes[i].Width + mouseGap, b.CenterY - mouse * 0.7f, mouse, mouse * 1.4f, scale, colors);
            }
            return bmp;
        }

        /// <summary>From the badge's middle (which the badge covers) to just short of the spot.</summary>
        private static void Arrow(Graphics g, float fromX, float fromY, float toX, float toY, float shortBy, float scale, SpotColors colors)
        {
            float dx = toX - fromX, dy = toY - fromY, length = MathF.Sqrt(dx * dx + dy * dy);
            if (length <= shortBy) return;
            dx /= length;
            dy /= length;
            float tipX = toX - dx * shortBy, tipY = toY - dy * shortBy, head = 7 * scale;
            foreach (var (color, extra) in new[] { (colors.Edge, 3f * scale), (colors.Line, 0f) })
            {
                using var pen = new Pen(color, 2f * scale + extra) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLine(pen, fromX, fromY, tipX, tipY);
                g.DrawLines(pen, new[]
                {
                    new PointF(tipX - (dx + dy) * head * 0.75f, tipY - (dy - dx) * head * 0.75f),
                    new PointF(tipX, tipY),
                    new PointF(tipX - (dx - dy) * head * 0.75f, tipY - (dy + dx) * head * 0.75f),
                });
            }
        }

        /// <summary>A mouse with its right button filled in.</summary>
        private static void Mouse(Graphics g, float x, float y, float width, float height, float scale, SpotColors colors)
        {
            using var shape = Round(x, y, width, height, width / 2);
            using var pen = new Pen(colors.Text, 1.3f * scale);
            using var brush = new SolidBrush(colors.Text);
            var before = g.Save();
            g.SetClip(new RectangleF(x + width / 2, y, width / 2, height * 0.48f));
            g.FillPath(brush, shape);
            g.Restore(before);
            g.DrawPath(pen, shape);
        }

        private static GraphicsPath Round(float x, float y, float width, float height, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(width, height)));
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + width - d, y, d, d, 270, 90);
            path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
            path.AddArc(x, y + height - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
