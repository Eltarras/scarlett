namespace Scarlett.Theming
{
    /// <summary>Token colors for surfaces drawn with GDI+ (performance HUD, desktop-controls overlay, cartridge art).</summary>
    public static class GdiPalette
    {
        public static System.Drawing.Color From(Windows.UI.Color color) => System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
        public static System.Drawing.Color From(Windows.UI.Color color, int alpha) => System.Drawing.Color.FromArgb(alpha, color.R, color.G, color.B);
    }
}
