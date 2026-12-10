using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;

namespace Scarlett.Controls
{
    /// <summary>
    /// The PlayStation faces Scarlett's prompts draw while a PlayStation pad is connected (see
    /// <see cref="Services.PadFace"/>). The ring around a prompt stays Scarlett's own, so a hint
    /// looks the same whatever pad it is drawn for: what changes inside it is the mark. The marks
    /// are cropped out of the pack's solid button discs — the pack knocks the glyph out of a disc
    /// and draws a ring of its own around it — and the Create and Options symbols are the pack's
    /// as they are. Icons: "PS5 Button Icons and Controls" by Zacksly, CC BY 3.0
    /// (https://zacksly.itch.io — see THIRD-PARTY-NOTICES.md).
    /// </summary>
    static class PlayStationGlyphs
    {
        /// <summary>A face button's mark (✕ ○ □ △) as an image, or null for anything else that is
        /// not one. dark picks the pack's black marks, for the few prompts drawn in dark ink on a
        /// light fill.</summary>
        internal static FrameworkElement? Face(string key, double size = 18, bool dark = false) => key switch
        {
            "A" => Mark("cross", size, dark),
            "B" => Mark("circle", size, dark),
            "X" => Mark("square", size, dark),
            "Y" => Mark("triangle", size, dark),
            _ => null,
        };

        /// <summary>The Options and Create symbols, where the Xbox prompts show ≡ and ⧉, or null.</summary>
        internal static FrameworkElement? Symbol(string key) => key switch
        {
            "≡" => Mark("options", 16),
            "⧉" => Mark("create", 16),
            _ => null,
        };

        private static Image Mark(string name, double size, bool dark = false) => new()
        {
            Source = new BitmapImage(new Uri($"ms-appx:///Assets/ButtonGlyphs/{name}{(dark ? "-dark" : "")}.png")),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
        };
    }
}
