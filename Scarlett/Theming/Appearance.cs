using Microsoft.UI.Dispatching;
using Scarlett.Services;
using System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Scarlett.Theming
{
    /// <summary>
    /// The accent and highlight choices (Settings → System → Colors, and the Colors page of the update screen and setup):
    /// applies the saved ones at launch, follows Windows' accent while that is the choice, and saves new ones. Every change
    /// raises <see cref="Palette.Changed"/> on the UI thread, which the shared brushes (TokenResources) and anything that
    /// keeps its own copy of a color listen to.
    /// </summary>
    internal static class Appearance
    {
        private static DispatcherQueue? _ui;
        // Kept alive: ColorValuesChanged stops when the UISettings is collected.
        private static UISettings? _windows;

        /// <summary>At launch, on the UI thread, before any window is built.</summary>
        internal static void Start()
        {
            _ui = DispatcherQueue.GetForCurrentThread();
            Apply();
            try
            {
                _windows = new UISettings();
                // Raised on a background thread, also for changes that aren't the accent; ApplyChoices only raises
                // Palette.Changed when a color really changed.
                _windows.ColorValuesChanged += (_, _) => _ui?.TryEnqueue(Apply);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Appearance] can't follow Windows' accent: {ex.Message}");
            }
        }

        /// <summary>The saved choices.</summary>
        internal static string Accent => SettingsStore.Data.AccentColor ?? Palette.WindowsAccentChoice;
        internal static string Highlight => SettingsStore.Data.HighlightColor ?? Palette.WhiteHighlight;

        /// <summary>Saves a new choice and shows it everywhere. Null keeps that one as it is.</summary>
        internal static void Choose(string? accent = null, string? highlight = null)
        {
            var d = SettingsStore.Data;
            if (accent != null) d.AccentColor = accent;
            if (highlight != null) d.HighlightColor = highlight;
            SettingsStore.Save();
            DebugLogger.Log($"[Appearance] accent {Accent}, highlight {Highlight}");
            Apply();
        }

        /// <summary>
        /// Shows a choice everywhere without saving it: the update screen and setup preview a color as it is selected, and
        /// save only when they finish. <see cref="Apply"/> puts the saved choices back.
        /// </summary>
        internal static void Preview(string? accent, string? highlight) => Show(accent ?? Accent, highlight ?? Highlight);

        /// <summary>Shows the saved choices (under the applied theme's colors, where it gives any).</summary>
        internal static void Apply() => Show(Accent, Highlight);

        // The applied theme's accent family and highlight, each null where the theme leaves the player's choice.
        private static Color? _themeAccent, _themeMuted, _themeDim, _themeRing;

        /// <summary>
        /// The applied theme's values for the accent family and the highlight (Layout/Rendering/PackageTokens.cs): each
        /// given one is shown instead of the player's choice, and null gives the player's choice back. Scarlett Default
        /// gives none, so applying it again shows the player's choices.
        /// </summary>
        internal static void UseThemeColors(Color? accent, Color? muted, Color? dim, Color? ring)
        {
            _themeAccent = accent;
            _themeMuted = muted;
            _themeDim = dim;
            _themeRing = ring;
            Apply();
        }

        private static void Show(string accent, string highlight)
        {
            Palette.Resolve(accent, highlight, out Color accentColor, out Color muted, out Color dim, out Color ring);
            Palette.SetAccentColors(_themeAccent ?? accentColor, _themeMuted ?? muted, _themeDim ?? dim, _themeRing ?? ring);
        }
    }
}
