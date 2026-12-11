using System;
using System.Collections.Generic;

namespace Scarlett.Theming
{
    /// <summary>
    /// The Theme entry of Settings → System → Accent colour and Highlight colour (docs/theme-packages.md, decision 3). A
    /// theme that sets an accent adds a Theme entry to the accent's choices, and applying the theme selects it; the player
    /// can pick another accent, and that wins. A theme that sets the highlight (<c>focusRing</c>) adds a Theme entry to the
    /// highlight's choices too, but the highlight stays the player's unless they pick it. The entry is saved as
    /// <see cref="Id"/>, which anything that doesn't know it (an older Scarlett, the widget's own choices) reads as the
    /// default: Windows' accent, a white highlight. Free of XAML.
    /// </summary>
    internal static class ThemeColorChoice
    {
        /// <summary>The saved choice that means "the theme's own colour". Saved in settings: never rename it.</summary>
        public const string Id = "theme";

        /// <summary>The tokens the accent's Theme entry takes from the theme, and the highlight's.</summary>
        public static readonly IReadOnlyList<string> AccentTokens = new[] { "accent", "accentMuted", "accentDim" };
        public const string HighlightToken = "focusRing";

        /// <summary>The choices a row offers: the Theme entry first while the theme in use gives the colour, then <paramref name="choices"/>.</summary>
        public static string[] Offer(IReadOnlyList<string> choices, bool themeGives)
        {
            var offered = new List<string>(choices.Count + 1);
            if (themeGives) offered.Add(Id);
            offered.AddRange(choices);
            return offered.ToArray();
        }

        /// <summary>Whether the theme's colour shows: the player picked Theme and the theme in use gives one.</summary>
        public static bool Shows(string? saved, bool themeGives) => themeGives && saved == Id;

        /// <summary>
        /// The accent choice once a theme is applied: Theme when the theme sets an accent, otherwise the player's choice as
        /// it was (a Theme choice left from another theme then shows the default until the player picks again or a theme
        /// with an accent returns).
        /// </summary>
        public static string? AccentAfterApply(string? saved, bool themeSetsAccent) => themeSetsAccent ? Id : saved;

        /// <summary>
        /// The colour tokens of the theme in use that the Command Center widget must not be sent, because the player's own
        /// choice shows instead: the accent family unless the accent is Theme, the highlight unless it is Theme.
        /// </summary>
        public static IReadOnlyList<string> HeldBack(bool accentIsTheme, bool highlightIsTheme)
        {
            var held = new List<string>();
            if (!accentIsTheme) held.AddRange(AccentTokens);
            if (!highlightIsTheme) held.Add(HighlightToken);
            return held;
        }
    }
}
