using Microsoft.UI.Xaml;

namespace Scarlett.Theming
{
    /// <summary>
    /// The few token values XAML reaches through {StaticResource}: style setters and shared resources, where x:Bind
    /// can't be used. Installed into the application's resources at startup, before any page is parsed.
    /// Everything else in XAML uses x:Bind to <see cref="Palette"/>, <see cref="TypeRamp"/> and <see cref="Shape"/>.
    /// scripts/check-tokens.py checks that every {StaticResource} key a page uses is defined here or in that page.
    /// </summary>
    internal static class TokenResources
    {
        internal static void Install(ResourceDictionary resources)
        {
            // Brushes
            resources["Muted"] = Palette.Paint(Palette.TextSecondary);
            resources["GlyphStroke"] = Palette.Paint(Palette.LightAt(Opacity.Glyph));
            resources["TokenTextBrush"] = Palette.Paint(Palette.Text);
            resources["TokenHairlineBrush"] = Palette.Paint(Palette.LightAt(Opacity.Hairline));

            // Type sizes
            resources["TokenCaption"] = TypeRamp.Caption;
            resources["TokenBodySmall"] = TypeRamp.BodySmall;

            // Corners
            resources["TokenCornerSmall"] = Shape.CornerSmall;
            resources["RoundGlyphCorner"] = Shape.PillCorner(22);   // the 22 × 22 round button glyph
            resources["IconButtonCorner"] = Shape.PillCorner(36);   // the 36 × 36 icon button
        }
    }
}
