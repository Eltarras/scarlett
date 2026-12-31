using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Scarlett.Services.MouseControls
{
    internal enum SpotIcon { View, Menu }

    /// <summary>What a button does now, beside the message: its icon as on the controller, and a word or two. The main one stands out.</summary>
    internal sealed record SpotHint(SpotIcon Icon, string Text, bool Main = false);

    /// <summary>The colours of the message, from the theme (DesktopControlsOverlay).</summary>
    internal readonly record struct SpotMessageColors(Color Back, Color Text, Color Line, Color Accent, Color OnAccent);

    /// <summary>
    /// Draws the message over a game while a click spot is set or removed: a short line, then the buttons that do something
    /// now, each with its icon and apart from the line, to be seen without reading it. GDI+ only.
    /// </summary>
    internal static class SpotMessageDrawing
    {
        /// <summary>Drawn smaller when it would be wider than <paramref name="room"/> pixels (a long translation, a small screen).</summary>
        public static Bitmap Render(string message, IReadOnlyList<SpotHint> hints, float scale, float room, string family, SpotMessageColors colors)
        {
            var bmp = RenderAt(message, hints, scale, family, colors);
            if (bmp.Width <= room) return bmp;
            float smaller = scale * room / bmp.Width;
            bmp.Dispose();
            return RenderAt(message, hints, smaller, family, colors);
        }

        private static Bitmap RenderAt(string message, IReadOnlyList<SpotHint> hints, float scale, string family, SpotMessageColors colors)
        {
            using var font = new Font(family, 16f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var probe = new Bitmap(1, 1);
            using var pg = Graphics.FromImage(probe);
            SizeF Measure(string s) => pg.MeasureString(s, font, PointF.Empty, StringFormat.GenericTypographic);

            float height = 56 * scale, pad = 22 * scale, gap = 20 * scale, between = 8 * scale;
            float chipHeight = 38 * scale, chipPad = 7 * scale, chipEnd = 15 * scale, icon = 26 * scale, iconGap = 8 * scale;
            float ChipWidth(SpotHint h) => chipPad + icon + iconGap + Measure(h.Text).Width + chipEnd;
            var text = Measure(message);
            float width = pad + text.Width + pad;
            if (hints.Count > 0) width = pad + text.Width + gap - between + (height - chipHeight) / 2;
            foreach (var h in hints) width += between + ChipWidth(h);

            var bmp = new Bitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var back = new SolidBrush(colors.Back))
            using (var shape = Round(0, 0, bmp.Width, bmp.Height, bmp.Height / 2f))
                g.FillPath(back, shape);
            using (var brush = new SolidBrush(colors.Text))
                g.DrawString(message, font, brush, pad, (height - text.Height) / 2, StringFormat.GenericTypographic);

            float x = pad + text.Width + gap, y = (height - chipHeight) / 2;
            foreach (var h in hints)
            {
                float w = ChipWidth(h);
                var ink = h.Main ? colors.OnAccent : colors.Text;
                using (var shape = Round(x, y, w, chipHeight, chipHeight / 2))
                {
                    if (h.Main)
                    {
                        using var fill = new SolidBrush(colors.Accent);
                        g.FillPath(fill, shape);
                    }
                    else
                    {
                        using var line = new Pen(colors.Line, 1.3f * scale);
                        g.DrawPath(line, shape);
                    }
                }
                Icon(g, h.Icon, x + chipPad, (height - icon) / 2, icon, ink, h.Main ? colors.Accent : colors.Back);
                using (var brush = new SolidBrush(ink))
                    g.DrawString(h.Text, font, brush, x + chipPad + icon + iconGap, (height - Measure(h.Text).Height) / 2, StringFormat.GenericTypographic);
                x += w + between;
            }
            return bmp;
        }

        /// <summary>The button as on the controller: a filled round with two overlapping squares (View) or three lines (Menu) in it.</summary>
        private static void Icon(Graphics g, SpotIcon icon, float x, float y, float size, Color ink, Color sign)
        {
            sign = Color.FromArgb(255, sign);
            using (var fill = new SolidBrush(ink)) g.FillEllipse(fill, x, y, size, size);
            float unit = size / 26;
            using var pen = new Pen(sign, 2f * unit) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (icon == SpotIcon.Menu)
            {
                for (int i = -1; i <= 1; i++)
                    g.DrawLine(pen, x + 7.5f * unit, y + (13 + i * 4.5f) * unit, x + 18.5f * unit, y + (13 + i * 4.5f) * unit);
                return;
            }
            // The square behind shows only where the one in front leaves it.
            g.DrawLines(pen, new[]
            {
                new PointF(x + 8.6f * unit, y + 15.2f * unit), new PointF(x + 7f * unit, y + 15.2f * unit), new PointF(x + 7f * unit, y + 7f * unit),
                new PointF(x + 15.2f * unit, y + 7f * unit), new PointF(x + 15.2f * unit, y + 8.6f * unit),
            });
            g.DrawRectangle(pen, x + 11.2f * unit, y + 11.2f * unit, 8f * unit, 8f * unit);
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
