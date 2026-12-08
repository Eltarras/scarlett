using System;
using Windows.UI;
using Windows.UI.ViewManagement;

// Scarlett's colors. This file uses only Windows.UI types (no WinUI or UWP XAML) and C# 8, so the Command Center widget
// (a UWP app inside Game Bar) compiles the same file and can't drift from Scarlett. Brush helpers live in Tokens.cs.
//
// The values follow Windows' own dark theme (WinUI's theme resources, which Game Bar and the Xbox full screen
// experience are built on): neutral greys, and the Windows accent color instead of a green of Scarlett's own.
// docs/design-tokens.md lists where each value comes from.
namespace Scarlett.Theming
{
    /// <summary>Colors. A token is a color; each use says how opaque it is (<see cref="Alpha"/>, <see cref="Opacity"/>).</summary>
    public static partial class Palette
    {
        // Backgrounds and surfaces
        /// <summary>App background behind every screen; also the fades over hero art. Windows: SolidBackgroundFillColorBaseAlt.</summary>
        public static Color Background { get; internal set; } = Rgb(0x0A0A0A);
        /// <summary>Home backdrop when the game has no hero art. Windows: SolidBackgroundFillColorSecondary.</summary>
        public static Color BackgroundPlain { get; internal set; } = Rgb(0x1C1C1C);
        /// <summary>Darker than <see cref="Surface"/>: Settings preview pane, Quick Resume dock, game menu toast.</summary>
        public static Color SurfaceSunken { get; internal set; } = Rgb(0x131313);
        /// <summary>Side panels, Settings, cards, toasts, the welcome tour card. Windows: SolidBackgroundFillColorSecondary.</summary>
        public static Color Surface { get; internal set; } = Rgb(0x1C1C1C);
        /// <summary>Dialogs and controls in the in-game menu, Friends detail, the achievement pop-up well.
        /// Windows: SolidBackgroundFillColorTertiary.</summary>
        public static Color SurfaceRaised { get; internal set; } = Rgb(0x282828);
        /// <summary>Solid fill of a focused row in Settings and the controller editors. Windows: LayerFillColorDefault's color.</summary>
        public static Color SurfaceFocused { get; internal set; } = Rgb(0x3A3A3A);
        /// <summary>Game tile before its artwork loads. Windows: SolidBackgroundFillColorQuarternary.</summary>
        public static Color ArtPlaceholder { get; internal set; } = Rgb(0x2C2C2C);

        // Lines
        /// <summary>Windows: DividerStrokeColorDefault (white at 0x15) over <see cref="Surface"/>.</summary>
        public static Color Divider { get; internal set; } = Rgb(0x2E2E2E);
        /// <summary>Card and window outlines.</summary>
        public static Color Border { get; internal set; } = Rgb(0x4A4A4A);

        // Text
        /// <summary>Primary text and icons. Windows: TextFillColorPrimary.</summary>
        public static Color Text { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>Text on artwork and cards.</summary>
        public static Color TextStrong { get; internal set; } = Rgb(0xE6E6E6);
        /// <summary>Long text: descriptions, tour body, game menu status.</summary>
        public static Color TextBody { get; internal set; } = Rgb(0xDCDCDC);
        /// <summary>Secondary text (what the XAML resource Muted was). Windows: TextFillColorSecondary (white at 0xC5).</summary>
        public static Color TextSecondary { get; internal set; } = Rgb(0xC5C5C5);
        /// <summary>Hints, button glyph labels, section labels.</summary>
        public static Color TextTertiary { get; internal set; } = Rgb(0xA9A9A9);
        /// <summary>Section headings in the in-game menu, steppers, Coming soon. Close to Windows' TextFillColorTertiary.</summary>
        public static Color TextDim { get; internal set; } = Rgb(0x969696);
        /// <summary>Text on light fills: selected rows, light buttons.</summary>
        public static Color TextOnLight { get; internal set; } = Rgb(0x111111);
        /// <summary>Text and icons on accent fills. Windows: TextOnAccentFillColorPrimary.</summary>
        public static Color TextOnAccent { get; internal set; } = Rgb(0x000000);

        // Overlays: use with an Opacity step (or a gradient stop's own opacity) through Alpha, LightAt or ShadeAt.
        /// <summary>White at low opacity: control fills, hairlines, progress tracks.</summary>
        public static Color OverlayLight { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>Black at partial opacity: scrims, badges and pills on art, art gradients.</summary>
        public static Color Shade { get; internal set; } = Rgb(0x000000);
        /// <summary>Opaque black: sleep veil, media viewer, shadows.</summary>
        public static Color Black { get; internal set; } = Rgb(0x000000);

        // Focus
        /// <summary>Windows: FocusStrokeColorOuter.</summary>
        public static Color FocusRing { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>The fill behind a focused list row.</summary>
        public static Color FocusFill { get; internal set; } = Argb(0x26FFFFFF);

        // Accent and states. The accent is the one the user picked in Windows (Settings → Personalization → Colors),
        // read once at start, in the shades Windows' dark theme uses. Scarlett's own greens are the fallback.
        /// <summary>Running state, selection, toggles, progress, update dot. Windows: SystemAccentColorLight2
        /// (AccentFillColorDefault in the dark theme).</summary>
        public static Color Accent { get; internal set; } = WindowsAccent(UIColorType.AccentLight2, 0x84E08C);
        /// <summary>Accent on a value that is not focused; the sleep screen's accent. Windows: SystemAccentColorLight1.</summary>
        public static Color AccentMuted { get; internal set; } = WindowsAccent(UIColorType.AccentLight1, 0x73BD83);
        /// <summary>Accent on a dim screen (sleep and download progress). Windows: SystemAccentColorDark1.</summary>
        public static Color AccentDim { get; internal set; } = WindowsAccent(UIColorType.AccentDark1, 0x3C9A4A);
        /// <summary>Xbox's brand green: Game Pass actions. Fixed, like the store colors.</summary>
        public static Color XboxGreen { get; } = Rgb(0x107C10);
        /// <summary>Play button fill.</summary>
        public static Color ButtonPrimary { get; internal set; } = Rgb(0xF2F2F2);
        /// <summary>Light fill of a selected tab, menu option, segment or switch knob.</summary>
        public static Color Selection { get; internal set; } = Rgb(0xEDEDED);
        /// <summary>Fill of destructive actions (close game, force close). Windows: the title bar's close button red.</summary>
        public static Color Danger { get; internal set; } = Rgb(0xC42B1C);
        /// <summary>Failure message text. Windows: SystemFillColorCritical.</summary>
        public static Color DangerText { get; internal set; } = Rgb(0xFF99A4);
        /// <summary>Windows: SystemFillColorCaution.</summary>
        public static Color Warning { get; internal set; } = Rgb(0xFCE100);
        /// <summary>Sale and achievement chips.</summary>
        public static Color Highlight { get; internal set; } = Rgb(0xFACC15);

        /// <summary>Store colors on the game page. Fixed: themes don't change them, so a store stays recognizable.</summary>
        public static class Store
        {
            public static Color Steam { get; } = Rgb(0x66C0F4);
            public static Color Xbox { get; } = Rgb(0x3CB043);
            public static Color Gog { get; } = Rgb(0xB388FF);
            public static Color Epic { get; } = Rgb(0xE5E5E5);
        }

        /// <summary>Initials background for friends without a picture. Identity colors: each friend keeps theirs.</summary>
        public static Color[] Avatars { get; internal set; } =
            { Rgb(0x6F5BD6), Rgb(0x3E8E5E), Rgb(0xB0563E), Rgb(0x2F6F8F), Rgb(0x8F6A2F), Rgb(0x7A3E6E) };

        /// <summary>Performance HUD metric colors: one per graph, so they stay apart (it also uses Accent, Highlight,
        /// white at 0xB0 and black at 0x96).</summary>
        public static class Hud
        {
            public static Color Blue { get; internal set; } = Rgb(0x60A5FA);
            public static Color Pink { get; internal set; } = Rgb(0xF472B6);
            public static Color Orange { get; internal set; } = Rgb(0xFB923C);
            public static Color Purple { get; internal set; } = Rgb(0xC084FC);
            public static Color Slate { get; internal set; } = Rgb(0x94A3B8);
        }

        /// <summary>The sleep and download screen's deliberately dim greys, brightest first, and its accents.</summary>
        public static class Sleep
        {
            public static Color Pale { get; internal set; } = Rgb(0xE2E2E2);
            public static Color Light { get; internal set; } = Rgb(0xD9D9D9);
            public static Color Title { get; internal set; } = Rgb(0xBBBBBB);
            public static Color GlowEnd { get; internal set; } = Rgb(0xA1A1A1);
            public static Color Hint { get; internal set; } = Rgb(0x919191);
            public static Color JobTitle { get; internal set; } = Rgb(0x8D8D8D);
            public static Color Status { get; internal set; } = Rgb(0x7C7C7C);
            public static Color Track { get; internal set; } = Rgb(0x727272);
            public static Color Faint { get; internal set; } = Rgb(0x5C5C5C);
            public static Color Accent { get; internal set; } = AccentMuted;
            public static Color Progress { get; internal set; } = AccentDim;
        }

        /// <summary>Line drawings of controllers and devices.</summary>
        public static class Illustration
        {
            public static Color Glass { get; internal set; } = Rgb(0x0C0C0C);
            public static Color Body { get; internal set; } = Rgb(0x161616);
            public static Color Idle { get; internal set; } = Rgb(0x1F1F1F);
            public static Color Mapped { get; internal set; } = Rgb(0x3A3A3A);
            public static Color Detail { get; internal set; } = Rgb(0x787878);
            public static Color Label { get; internal set; } = Rgb(0x919191);
            public static Color Line { get; internal set; } = Rgb(0xC1C1C1);
            public static Color Bright { get; internal set; } = Rgb(0xEAEAEA);
        }

        /// <summary>Onboarding background gradient, top to bottom: neutral, with a trace of the accent at the bottom.</summary>
        public static class Onboarding
        {
            public static Color GradientStart { get; internal set; } = Rgb(0x131313);
            public static Color GradientMiddle { get; internal set; } = Rgb(0x1C1C1C);
            public static Color GradientEnd { get; internal set; } = Mix(Rgb(0x2C2C2C), AccentDim, 0.15);
        }

        // Helpers
        /// <summary>The color at the given opacity (0–255), e.g. Alpha(Background, 0xE0) for a gradient stop.</summary>
        public static Color Alpha(Color color, int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);
        /// <summary><see cref="OverlayLight"/> at an <see cref="Opacity"/> step.</summary>
        public static Color LightAt(int alpha) => Alpha(OverlayLight, alpha);
        /// <summary><see cref="Shade"/> at an <see cref="Opacity"/> step (or a gradient stop's opacity).</summary>
        public static Color ShadeAt(int alpha) => Alpha(Shade, alpha);
        /// <summary>An opaque color <paramref name="amount"/> (0–1) of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
        public static Color Mix(Color from, Color to, double amount) => Color.FromArgb(0xFF,
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));

        internal static Color Rgb(uint rgb) => Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        internal static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

        /// <summary>A shade of the Windows accent color, or <paramref name="fallback"/> when Windows can't say.</summary>
        private static Color WindowsAccent(UIColorType shade, uint fallback)
        {
            try
            {
                Color c = new UISettings().GetColorValue(shade);
                if (c.A != 0) return Color.FromArgb(0xFF, c.R, c.G, c.B);
            }
            catch (Exception) { }
            return Rgb(fallback);
        }
    }

    /// <summary>Opacity steps for <see cref="Palette.OverlayLight"/> and <see cref="Palette.Shade"/> (0–255).
    /// Gradient stops over artwork keep their own opacity instead.</summary>
    public static class Opacity
    {
        // White (OverlayLight)
        public const byte Subtle = 0x14;
        public const byte Hairline = 0x1A;
        public const byte Fill = 0x24;
        public const byte Strong = 0x33;
        public const byte Stronger = 0x40;
        public const byte FocusDim = 0x60;
        public const byte Half = 0x80;
        public const byte Text = 0xB0;
        public const byte Glyph = 0xE6;
        // Black (Shade)
        public const byte Pill = 0x8C;
        public const byte Scrim = 0x99;
        public const byte Badge = 0xD9;
    }
}
