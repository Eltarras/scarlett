using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System;
using Windows.UI;
using Windows.UI.Text;

// Scarlett's design tokens: every color, type size, radius, timing and component measurement the launcher draws with.
// These hold Scarlett Default's values. Themes (docs/modular-architecture.md, phase 5) load their own values into
// the same properties before the shell is built; nothing outside this folder writes a color or size literal
// (scripts/check-tokens.py enforces that). Names follow docs/design-tokens.md.
//
// The classes are public so XAML can reach them with x:Bind, e.g.
//   Background="{x:Bind t:Palette.Paint(t:Palette.Surface)}"
//   Color="{x:Bind t:Palette.Alpha(t:Palette.Background, 224)}"
//   FontSize="{x:Bind t:TypeRamp.Body}"  CornerRadius="{x:Bind t:Shape.CornerMedium}"
// with xmlns:t="using:Scarlett.Theming".
namespace Scarlett.Theming
{
    /// <summary>Colors. A token is a color; each use says how opaque it is (<see cref="Alpha"/>, <see cref="Opacity"/>).</summary>
    public static class Palette
    {
        // Backgrounds and surfaces
        /// <summary>App background behind every screen; also the fades over hero art.</summary>
        public static Color Background { get; internal set; } = Rgb(0x0D0F0E);
        /// <summary>Home backdrop when the game has no hero art.</summary>
        public static Color BackgroundPlain { get; internal set; } = Rgb(0x16181A);
        /// <summary>Darker than <see cref="Surface"/>: Settings preview pane, Quick Resume dock, game menu toast.</summary>
        public static Color SurfaceSunken { get; internal set; } = Rgb(0x111412);
        /// <summary>Side panels, Settings, cards, toasts, the welcome tour card.</summary>
        public static Color Surface { get; internal set; } = Rgb(0x1A1D1B);
        /// <summary>Dialogs and controls in the in-game menu, Friends detail, the achievement pop-up well.</summary>
        public static Color SurfaceRaised { get; internal set; } = Rgb(0x232625);
        /// <summary>Solid fill of a focused row in Settings and the controller editors.</summary>
        public static Color SurfaceFocused { get; internal set; } = Rgb(0x3A3F3B);
        /// <summary>Game tile before its artwork loads.</summary>
        public static Color ArtPlaceholder { get; internal set; } = Rgb(0x2A2E31);

        // Lines
        public static Color Divider { get; internal set; } = Rgb(0x2C312D);
        /// <summary>Card and window outlines.</summary>
        public static Color Border { get; internal set; } = Rgb(0x4A524D);

        // Text
        /// <summary>Primary text and icons.</summary>
        public static Color Text { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>Text on artwork and cards.</summary>
        public static Color TextStrong { get; internal set; } = Rgb(0xE6E6E6);
        /// <summary>Long text: descriptions, tour body, game menu status.</summary>
        public static Color TextBody { get; internal set; } = Rgb(0xDCDCDC);
        /// <summary>Secondary text (what the XAML resource Muted was).</summary>
        public static Color TextSecondary { get; internal set; } = Rgb(0xC9CFCB);
        /// <summary>Hints, button glyph labels, section labels.</summary>
        public static Color TextTertiary { get; internal set; } = Rgb(0xA3ABA6);
        /// <summary>Section headings in the in-game menu, steppers, Coming soon.</summary>
        public static Color TextDim { get; internal set; } = Rgb(0x8F9892);
        /// <summary>Text on light fills: selected rows, light buttons.</summary>
        public static Color TextOnLight { get; internal set; } = Rgb(0x111111);
        /// <summary>Text and icons on accent fills.</summary>
        public static Color TextOnAccent { get; internal set; } = Rgb(0x0B1A0C);

        // Overlays: use with an Opacity step (or a gradient stop's own opacity) through Alpha, LightAt or ShadeAt.
        /// <summary>White at low opacity: control fills, hairlines, progress tracks.</summary>
        public static Color OverlayLight { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>Black at partial opacity: scrims, badges and pills on art, art gradients.</summary>
        public static Color Shade { get; internal set; } = Rgb(0x000000);
        /// <summary>Opaque black: sleep veil, media viewer, shadows.</summary>
        public static Color Black { get; internal set; } = Rgb(0x000000);

        // Focus
        public static Color FocusRing { get; internal set; } = Rgb(0xFFFFFF);
        /// <summary>The fill behind a focused list row.</summary>
        public static Color FocusFill { get; internal set; } = Argb(0x26FFFFFF);

        // Accent and states
        /// <summary>Scarlett green: running state, selection, toggles, progress, update dot.</summary>
        public static Color Accent { get; internal set; } = Rgb(0x84E08C);
        /// <summary>Accent on a value that is not focused.</summary>
        public static Color AccentMuted { get; internal set; } = Rgb(0x73BD83);
        /// <summary>Play button focus ring in the Home hero; Game Pass actions.</summary>
        public static Color XboxGreen { get; internal set; } = Rgb(0x107C10);
        /// <summary>Play button fill.</summary>
        public static Color ButtonPrimary { get; internal set; } = Rgb(0xF2F2F2);
        /// <summary>Light fill of a selected tab, menu option, segment or switch knob.</summary>
        public static Color Selection { get; internal set; } = Rgb(0xECEEED);
        public static Color Danger { get; internal set; } = Rgb(0xEF4444);
        /// <summary>Failure message text.</summary>
        public static Color DangerText { get; internal set; } = Rgb(0xF08A7E);
        public static Color Warning { get; internal set; } = Rgb(0xF59E0B);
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

        /// <summary>Initials background for friends without a picture.</summary>
        public static Color[] Avatars { get; internal set; } =
            { Rgb(0x6F5BD6), Rgb(0x3E8E5E), Rgb(0xB0563E), Rgb(0x2F6F8F), Rgb(0x8F6A2F), Rgb(0x7A3E6E) };

        /// <summary>Performance HUD metric colors (it also uses Accent, Highlight, white at 0xB0 and black at 0x96).</summary>
        public static class Hud
        {
            public static Color Blue { get; internal set; } = Rgb(0x60A5FA);
            public static Color Pink { get; internal set; } = Rgb(0xF472B6);
            public static Color Orange { get; internal set; } = Rgb(0xFB923C);
            public static Color Purple { get; internal set; } = Rgb(0xC084FC);
            public static Color Slate { get; internal set; } = Rgb(0x94A3B8);
        }

        /// <summary>The sleep and download screen's deliberately dim palette, brightest first.</summary>
        public static class Sleep
        {
            public static Color Pale { get; internal set; } = Rgb(0xDDE4DF);
            public static Color Light { get; internal set; } = Rgb(0xD5DBD7);
            public static Color Title { get; internal set; } = Rgb(0xB4BDB7);
            public static Color GlowEnd { get; internal set; } = Rgb(0x9AA49E);
            public static Color Hint { get; internal set; } = Rgb(0x8A948D);
            public static Color JobTitle { get; internal set; } = Rgb(0x869089);
            public static Color Status { get; internal set; } = Rgb(0x747F78);
            public static Color Track { get; internal set; } = Rgb(0x6B756E);
            public static Color Faint { get; internal set; } = Rgb(0x555F58);
            public static Color Accent { get; internal set; } = Rgb(0x4E9F5A);
            public static Color Progress { get; internal set; } = Rgb(0x3C9A4A);
        }

        /// <summary>Line drawings of controllers and devices.</summary>
        public static class Illustration
        {
            public static Color Glass { get; internal set; } = Rgb(0x0A0D0B);
            public static Color Body { get; internal set; } = Rgb(0x121714);
            public static Color Idle { get; internal set; } = Rgb(0x1A201D);
            public static Color Mapped { get; internal set; } = Rgb(0x323D38);
            public static Color Detail { get; internal set; } = Rgb(0x6F7B75);
            public static Color Label { get; internal set; } = Rgb(0x8A948E);
            public static Color Line { get; internal set; } = Rgb(0xB8C4BD);
            public static Color Bright { get; internal set; } = Rgb(0xE6EBE8);
        }

        /// <summary>Onboarding background gradient, top to bottom.</summary>
        public static class Onboarding
        {
            public static Color GradientStart { get; internal set; } = Rgb(0x111414);
            public static Color GradientMiddle { get; internal set; } = Rgb(0x171D1A);
            public static Color GradientEnd { get; internal set; } = Rgb(0x25312A);
        }

        // Helpers
        /// <summary>The color at the given opacity (0–255), e.g. Alpha(Background, 0xE0) for a gradient stop.</summary>
        public static Color Alpha(Color color, int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);
        /// <summary><see cref="OverlayLight"/> at an <see cref="Opacity"/> step.</summary>
        public static Color LightAt(int alpha) => Alpha(OverlayLight, alpha);
        /// <summary><see cref="Shade"/> at an <see cref="Opacity"/> step (or a gradient stop's opacity).</summary>
        public static Color ShadeAt(int alpha) => Alpha(Shade, alpha);
        /// <summary>A new brush of the color (brushes aren't shared, so code that changes a brush changes only its own).</summary>
        public static SolidColorBrush Paint(Color color) => new(color);
        /// <summary>A new brush of the color at the given opacity.</summary>
        public static SolidColorBrush PaintAlpha(Color color, int alpha) => new(Alpha(color, alpha));
        /// <summary>The transparent color, for gradient ends and "no fill". Not a theme token.</summary>
        public static Color Clear => Microsoft.UI.Colors.Transparent;

        internal static Color Rgb(uint rgb) => Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        internal static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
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

    /// <summary>Type sizes (effective pixels), weights and spacing.</summary>
    public static class TypeRamp
    {
        public static double Caption { get; internal set; } = 11;
        public static double Label { get; internal set; } = 12;
        public static double BodySmall { get; internal set; } = 13;
        public static double Body { get; internal set; } = 14;
        public static double BodyLarge { get; internal set; } = 15;
        public static double Subtitle { get; internal set; } = 16;
        public static double TitleSmall { get; internal set; } = 18;
        public static double Title { get; internal set; } = 22;
        public static double TitleLarge { get; internal set; } = 24;
        public static double Headline { get; internal set; } = 30;
        /// <summary>A game title that leads a screen but isn't the Home hero: the compact hero, the in-game menu.</summary>
        public static double Spotlight { get; internal set; } = 40;
        public static double Display { get; internal set; } = 34;
        public static double Hero { get; internal set; } = 48;
        public static double HeroLarge { get; internal set; } = 56;

        public static FontWeight Regular { get; internal set; } = Microsoft.UI.Text.FontWeights.Normal;
        public static FontWeight Medium { get; internal set; } = Microsoft.UI.Text.FontWeights.Medium;
        public static FontWeight SemiBold { get; internal set; } = Microsoft.UI.Text.FontWeights.SemiBold;
        public static FontWeight Bold { get; internal set; } = Microsoft.UI.Text.FontWeights.Bold;
        /// <summary>Large titles (hero, game page).</summary>
        public static FontWeight DisplayWeight { get; internal set; } = Microsoft.UI.Text.FontWeights.ExtraBold;

        /// <summary>Letter spacing of the small uppercase section labels (CharacterSpacing units).</summary>
        public static int OverlineSpacing { get; internal set; } = 80;

        /// <summary>Font for surfaces drawn with GDI+ (HUD, desktop-controls overlay, cartridge art).</summary>
        public static string GdiFamily { get; internal set; } = "Segoe UI";
        public static string GdiFamilySemibold { get; internal set; } = "Segoe UI Semibold";
    }

    /// <summary>Corner radii and focus ring geometry.</summary>
    public static class Shape
    {
        public static double RadiusSmall { get; internal set; } = 6;
        public static double RadiusMedium { get; internal set; } = 8;
        public static double RadiusLarge { get; internal set; } = 10;
        public static double RadiusXL { get; internal set; } = 12;
        public static double RadiusXXL { get; internal set; } = 16;

        /// <summary>Gap between an element and the focus ring drawn around it.</summary>
        public static double RingGap { get; internal set; } = 3;
        /// <summary>Radius of the focus ring around a tile with <see cref="RadiusMedium"/> corners.</summary>
        public static double FocusRingRadius => RadiusMedium + RingGap;
        public static double FocusRingWidth { get; internal set; } = 2;
        /// <summary>Ring width on tiles, the game page and the cartridge ring.</summary>
        public static double FocusRingWidthLarge { get; internal set; } = 3;

        /// <summary>Radius of a focus ring drawn <see cref="RingGap"/> outside an element with this radius.</summary>
        public static double RingAround(double radius) => radius + RingGap;

        public static CornerRadius CornerSmall => new(RadiusSmall);
        public static CornerRadius CornerMedium => new(RadiusMedium);
        public static CornerRadius CornerLarge => new(RadiusLarge);
        public static CornerRadius CornerXL => new(RadiusXL);
        public static CornerRadius CornerXXL => new(RadiusXXL);
        public static CornerRadius CornerFocusRing => new(FocusRingRadius);

        /// <summary>Fully rounded ends for an element of this height (or a circle of this diameter).</summary>
        public static double Pill(double height) => height / 2;
        public static CornerRadius PillCorner(double height) => new(height / 2);
        public static Thickness FocusRingThickness => new(FocusRingWidth);
        public static Thickness FocusRingThicknessLarge => new(FocusRingWidthLarge);
    }

    /// <summary>Animation timings. Every duration and speed goes through <see cref="Scale"/>.</summary>
    public static class Motion
    {
        /// <summary>Multiplies every duration (and divides speeds). 0 = no motion (reduced motion).</summary>
        public static double Scale { get; internal set; } = 1.0;

        public static TimeSpan Quick => Scaled(90);
        public static TimeSpan Fast => Scaled(150);
        public static TimeSpan Normal => Scaled(220);
        public static TimeSpan Slow => Scaled(350);

        /// <summary>Home row tile growth: exponential ease rate per second.</summary>
        public static double TileSpeed => Speed(13);
        /// <summary>Focus ring glide on Home and in grids.</summary>
        public static double RingSpeed => Speed(18);
        public static double ScrollSpeed => Speed(11);

        /// <summary>A choreographed step that keeps its own timing (tab indicator, sleep screen, resume transition).</summary>
        // Never zero: composition animations refuse a zero duration, so reduced motion becomes 1 ms.
        public static TimeSpan Scaled(double milliseconds) => TimeSpan.FromMilliseconds(Math.Max(1, milliseconds * Scale));
        private static double Speed(double perSecond) => Scale <= 0 ? 1000 : perSecond / Scale;
    }

    /// <summary>Blur and glow amounts.</summary>
    public static class Effects
    {
        public static int MenuBlurRadius { get; internal set; } = 3;
        public static int MenuRecordedBlurRadius { get; internal set; } = 1;
        public static double HeroFrost { get; internal set; } = 0.5;
        public static double CardGlowResting { get; internal set; } = 0.5;
        public static double CardGlowFocused { get; internal set; } = 1;
    }

    /// <summary>Measurements of shared components. Margins and padding elsewhere stay in place until layouts take them
    /// over (phase 4); these are the ones the smart primitives will expose as parameters.</summary>
    public static class Metrics
    {
        public static class HomeRow
        {
            public static double FocusHeight { get; internal set; } = 210;
            public static double WideTileHeight { get; internal set; } = 126;
            public static double TileSquare { get; internal set; } = 150;
            public static double PortraitTileHeight { get; internal set; } = 180;
            public static double TileGap { get; internal set; } = 14;
            public static double RowLeft { get; internal set; } = 64;
            public static double RingPad { get; internal set; } = 6;
            public static double CartridgeLift { get; internal set; } = 2;
            /// <summary>Gap between Quick Resume groups.</summary>
            public static double GroupGap { get; internal set; } = 44;
        }

        public static class Shelf
        {
            public static double TileWidth { get; internal set; } = 230;
            public static double TileHeight { get; internal set; } = 129;
            public static double CoverWidth { get; internal set; } = 158;
            public static double CoverHeight { get; internal set; } = 237;
            public static double TileGap { get; internal set; } = 7;
            public static double Bleed { get; internal set; } = 32;
            public static double GlowTop { get; internal set; } = 14;
            public static double GlowBottom { get; internal set; } = 40;
        }

        public static class CoverGrid
        {
            public static double CardInsets { get; internal set; } = 12;
            public static double SideBleed { get; internal set; } = 28;
            public static double TopBleed { get; internal set; } = 12;
        }

        public static class List
        {
            public static double RowHeight { get; internal set; } = 52;
            public static double HeaderHeight { get; internal set; } = 44;
            public static double IndentWidth { get; internal set; } = 30;
        }

        public static class Settings
        {
            public static double RailPlainRow { get; internal set; } = 52;
            public static double RailSummaryRow { get; internal set; } = 50;
            public static double RailMinRow { get; internal set; } = 36;
            public static double RailMaxRow { get; internal set; } = 54;
            public static double HubCompactRow { get; internal set; } = 150;
        }

        public static class LibraryRail
        {
            public static double Row { get; internal set; } = 42;
            public static double Gap { get; internal set; } = 6;
            public static double Header { get; internal set; } = 34;
        }

        public static class GameMenu
        {
            public static double Pad { get; internal set; } = 40;
            public static double RailWidth { get; internal set; } = 84;
            public static double TopBarHeight { get; internal set; } = 76;
            public static double RailTopLine { get; internal set; } = 68;
            public static double FooterHeight { get; internal set; } = 60;
            public static double SidebarMinWidth { get; internal set; } = 400;
            public static double SidebarMaxWidth { get; internal set; } = 520;
            public static double SidebarInset { get; internal set; } = 18;
            public static double ResumeHeight { get; internal set; } = 64;
            public static double ActionTileHeight { get; internal set; } = 104;
            public static double QuickTileGap { get; internal set; } = 10;
            public static double BoardMinColumn { get; internal set; } = 340;
            public static double BoardMaxColumn { get; internal set; } = 520;
            public static double BoardColumnGap { get; internal set; } = 20;
            public static double BoardCardGap { get; internal set; } = 16;
            public static double CardPadX { get; internal set; } = 16;
            public static double CardPadY { get; internal set; } = 14;
            public static double SettingsDetailHeight { get; internal set; } = 82;
            public static double SettingsTopPad { get; internal set; } = 8;
        }

        public static class AchievementPopup
        {
            public static double Edge { get; internal set; } = 28;
            public static double Side { get; internal set; } = 24;
        }

        public static class KeyPicker
        {
            public static double KeySize { get; internal set; } = 58;
            public static double Gap { get; internal set; } = 6;
        }
    }
}
