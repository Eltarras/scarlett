using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using Windows.UI;
using Windows.UI.Text;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// The current value of each token a layout can name, read from <see cref="Palette"/>, <see cref="TypeRamp"/>,
    /// <see cref="Shape"/>, <see cref="Motion"/>, <see cref="Effects"/> and <see cref="Metrics"/> when a generic node is
    /// built. The accent family and the highlight are handed out as the shared brushes that follow the player's choice
    /// (and an applied theme's), so a node drawn with them changes with them.
    /// </summary>
    internal static class LayoutTokens
    {
        /// <summary>A number from the plan: a literal, or a size, radius, measure or duration (in milliseconds) token.</summary>
        public static double? Number(PlanValue value) => value.Kind switch
        {
            PlanValueKind.Number => value.Number,
            PlanValueKind.Token => NumberToken(value.Text!),
            _ => null,
        };

        /// <summary>A color from the plan: a literal or a color token.</summary>
        public static Color? Color(PlanValue value) => value.Kind switch
        {
            PlanValueKind.Color => Palette.Argb(value.Argb),
            PlanValueKind.Token => ColorToken(value.Text!),
            _ => null,
        };

        /// <summary>A brush for a color from the plan: the shared, following brush for the accent family and the highlight, a new one otherwise.</summary>
        public static Brush? Brush(PlanValue value)
        {
            if (value.Kind == PlanValueKind.Token)
                switch (value.Text)
                {
                    case "accent": return Palette.AccentBrush;
                    case "accentMuted": return Palette.AccentMutedBrush;
                    case "accentDim": return Palette.AccentDimBrush;
                    case "focusRing": return Palette.FocusRingBrush;
                }
            return Color(value) is Color color ? new SolidColorBrush(color) : null;
        }

        /// <summary>A type weight by the word a layout writes.</summary>
        public static FontWeight? Weight(PlanValue value) => value.Text switch
        {
            "regular" => TypeRamp.Regular,
            "medium" => TypeRamp.Medium,
            "semiBold" => TypeRamp.SemiBold,
            "bold" => TypeRamp.Bold,
            "display" => TypeRamp.DisplayWeight,
            _ => null,
        };

        public static Color? ColorToken(string name) => name switch
        {
            "background" => Palette.Background,
            "backgroundPlain" => Palette.BackgroundPlain,
            "surfaceSunken" => Palette.SurfaceSunken,
            "surface" => Palette.Surface,
            "surfaceRaised" => Palette.SurfaceRaised,
            "surfaceFocused" => Palette.SurfaceFocused,
            "artPlaceholder" => Palette.ArtPlaceholder,
            "gameBarChrome" => Palette.GameBarChrome,
            "divider" => Palette.Divider,
            "border" => Palette.Border,
            "text" => Palette.Text,
            "textStrong" => Palette.TextStrong,
            "textBody" => Palette.TextBody,
            "textSecondary" => Palette.TextSecondary,
            "textTertiary" => Palette.TextTertiary,
            "textDim" => Palette.TextDim,
            "textOnLight" => Palette.TextOnLight,
            "textOnAccent" => Palette.TextOnAccent,
            "overlayLight" => Palette.OverlayLight,
            "shade" => Palette.Shade,
            "black" => Palette.Black,
            "focusRing" => Palette.FocusRing,
            "focusFill" => Palette.FocusFill,
            "accent" => Palette.Accent,
            "accentMuted" => Palette.AccentMuted,
            "accentDim" => Palette.AccentDim,
            "xboxGreen" => Palette.XboxGreen,
            "buttonPrimary" => Palette.ButtonPrimary,
            "selection" => Palette.Selection,
            "danger" => Palette.Danger,
            "dangerText" => Palette.DangerText,
            "warning" => Palette.Warning,
            "callout" => Palette.Callout,
            _ => null,
        };

        public static double? NumberToken(string name)
        {
            if (TypeSize(name) is double size) return size;
            if (Radius(name) is double radius) return radius;
            if (Duration(name) is TimeSpan duration) return duration.TotalMilliseconds;
            return Measure(name);
        }

        private static double? TypeSize(string name) => name switch
        {
            "caption" => TypeRamp.Caption,
            "label" => TypeRamp.Label,
            "bodySmall" => TypeRamp.BodySmall,
            "body" => TypeRamp.Body,
            "bodyLarge" => TypeRamp.BodyLarge,
            "subtitle" => TypeRamp.Subtitle,
            "titleSmall" => TypeRamp.TitleSmall,
            "title" => TypeRamp.Title,
            "titleLarge" => TypeRamp.TitleLarge,
            "headline" => TypeRamp.Headline,
            "spotlight" => TypeRamp.Spotlight,
            "display" => TypeRamp.Display,
            "hero" => TypeRamp.Hero,
            "heroLarge" => TypeRamp.HeroLarge,
            _ => null,
        };

        private static double? Radius(string name) => name switch
        {
            "radiusSmall" => Shape.RadiusSmall,
            "radiusMedium" => Shape.RadiusMedium,
            "radiusLarge" => Shape.RadiusLarge,
            "radiusXL" => Shape.RadiusXL,
            "radiusXXL" => Shape.RadiusXXL,
            "focusRingRadius" => Shape.FocusRingRadius,
            _ => null,
        };

        private static TimeSpan? Duration(string name) => name switch
        {
            "durationQuick" => Motion.Quick,
            "durationFast" => Motion.Fast,
            "durationNormal" => Motion.Normal,
            "durationSlow" => Motion.Slow,
            _ => null,
        };

        private static double? Measure(string name) => name switch
        {
            "focusRingWidth" => Shape.FocusRingWidth,
            "focusRingWidthLarge" => Shape.FocusRingWidthLarge,
            "ringGap" => Shape.RingGap,
            "overlineSpacing" => TypeRamp.OverlineSpacing,
            "tileSpeed" => Motion.TileSpeed,
            "ringSpeed" => Motion.RingSpeed,
            "scrollSpeed" => Motion.ScrollSpeed,
            "motionScale" => Motion.Scale,
            "menuBlur" => Effects.MenuBlurRadius,
            "menuBlurRecorded" => Effects.MenuRecordedBlurRadius,
            "heroFrost" => Effects.HeroFrost,
            "cardGlowResting" => Effects.CardGlowResting,
            "cardGlowFocused" => Effects.CardGlowFocused,
            "homeRow.focusHeight" => Metrics.HomeRow.FocusHeight,
            "homeRow.wideTileHeight" => Metrics.HomeRow.WideTileHeight,
            "homeRow.tileSquare" => Metrics.HomeRow.TileSquare,
            "homeRow.portraitTileHeight" => Metrics.HomeRow.PortraitTileHeight,
            "homeRow.tileGap" => Metrics.HomeRow.TileGap,
            "homeRow.rowLeft" => Metrics.HomeRow.RowLeft,
            "homeRow.ringPad" => Metrics.HomeRow.RingPad,
            "homeRow.cartridgeLift" => Metrics.HomeRow.CartridgeLift,
            "homeRow.groupGap" => Metrics.HomeRow.GroupGap,
            "shelf.tileWidth" => Metrics.Shelf.TileWidth,
            "shelf.tileHeight" => Metrics.Shelf.TileHeight,
            "shelf.coverWidth" => Metrics.Shelf.CoverWidth,
            "shelf.coverHeight" => Metrics.Shelf.CoverHeight,
            "shelf.tileGap" => Metrics.Shelf.TileGap,
            "shelf.bleed" => Metrics.Shelf.Bleed,
            "shelf.glowTop" => Metrics.Shelf.GlowTop,
            "shelf.glowBottom" => Metrics.Shelf.GlowBottom,
            "coverGrid.cardInsets" => Metrics.CoverGrid.CardInsets,
            "coverGrid.sideBleed" => Metrics.CoverGrid.SideBleed,
            "coverGrid.topBleed" => Metrics.CoverGrid.TopBleed,
            "list.rowHeight" => Metrics.List.RowHeight,
            "list.headerHeight" => Metrics.List.HeaderHeight,
            "list.indentWidth" => Metrics.List.IndentWidth,
            "settings.railPlainRow" => Metrics.Settings.RailPlainRow,
            "settings.railSummaryRow" => Metrics.Settings.RailSummaryRow,
            "settings.railMinRow" => Metrics.Settings.RailMinRow,
            "settings.railMaxRow" => Metrics.Settings.RailMaxRow,
            "settings.hubCompactRow" => Metrics.Settings.HubCompactRow,
            "libraryRail.row" => Metrics.LibraryRail.Row,
            "libraryRail.gap" => Metrics.LibraryRail.Gap,
            "libraryRail.header" => Metrics.LibraryRail.Header,
            "gameMenu.pad" => Metrics.GameMenu.Pad,
            "gameMenu.railWidth" => Metrics.GameMenu.RailWidth,
            "gameMenu.topBarHeight" => Metrics.GameMenu.TopBarHeight,
            "gameMenu.railTopLine" => Metrics.GameMenu.RailTopLine,
            "gameMenu.footerHeight" => Metrics.GameMenu.FooterHeight,
            "gameMenu.sidebarMinWidth" => Metrics.GameMenu.SidebarMinWidth,
            "gameMenu.sidebarMaxWidth" => Metrics.GameMenu.SidebarMaxWidth,
            "gameMenu.sidebarInset" => Metrics.GameMenu.SidebarInset,
            "gameMenu.resumeHeight" => Metrics.GameMenu.ResumeHeight,
            "gameMenu.actionTileHeight" => Metrics.GameMenu.ActionTileHeight,
            "gameMenu.quickTileGap" => Metrics.GameMenu.QuickTileGap,
            "gameMenu.boardMinColumn" => Metrics.GameMenu.BoardMinColumn,
            "gameMenu.boardMaxColumn" => Metrics.GameMenu.BoardMaxColumn,
            "gameMenu.boardColumnGap" => Metrics.GameMenu.BoardColumnGap,
            "gameMenu.boardCardGap" => Metrics.GameMenu.BoardCardGap,
            "gameMenu.cardPadX" => Metrics.GameMenu.CardPadX,
            "gameMenu.cardPadY" => Metrics.GameMenu.CardPadY,
            "gameMenu.settingsDetailHeight" => Metrics.GameMenu.SettingsDetailHeight,
            "gameMenu.settingsTopPad" => Metrics.GameMenu.SettingsTopPad,
            "achievementPopup.edge" => Metrics.AchievementPopup.Edge,
            "achievementPopup.side" => Metrics.AchievementPopup.Side,
            "keyPicker.keySize" => Metrics.KeyPicker.KeySize,
            "keyPicker.gap" => Metrics.KeyPicker.Gap,
            _ => null,
        };
    }

    /// <summary>
    /// Applies a loaded theme's token values (docs/layout-renderer.md, "Token values"). In this step only the tokens that
    /// already change while Scarlett runs are applied: the accent family and the highlight, through
    /// <see cref="Appearance"/>, the path the player's own color choices take, so everything drawn with the shared
    /// brushes changes at once. Every other token a theme sets is valid, and logged once as not applied until the shell
    /// is drawn from its layout. Applying Scarlett Default (which sets none) or <see cref="RestoreDefault"/> gives the
    /// player's own choices back. UI thread only.
    /// </summary>
    internal static class PackageTokens
    {
        private static readonly HashSet<string> Logged = new(StringComparer.Ordinal);

        /// <summary>Applies <paramref name="theme"/>'s token values, as far as this step applies any.</summary>
        public static void Apply(LoadedTheme theme)
        {
            var values = TokenValues.From(theme.Tokens);
            Appearance.UseThemeColors(ColorOf(values, "accent"), ColorOf(values, "accentMuted"), ColorOf(values, "accentDim"), ColorOf(values, "focusRing"));
            foreach (var name in values.NotAppliedYet())
                if (Logged.Add(theme.Id + "/" + name))
                    DebugLogger.Log($"[Layout] {theme.Id} sets the token \"{name}\", which isn't applied until the shell is drawn from its layout.");
        }

        /// <summary>Takes any theme's values off the accent family and the highlight: the player's own choices show again.</summary>
        public static void RestoreDefault() => Appearance.UseThemeColors(null, null, null, null);

        private static Color? ColorOf(TokenValues values, string name) => values.Color(name) is uint argb ? Palette.Argb(argb) : null;
    }
}
