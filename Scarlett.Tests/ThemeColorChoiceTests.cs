using Scarlett.Layout;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The Theme entry of Settings → System → Accent colour and Highlight colour (decision 3): offered while the theme in
    /// use gives the colour, selected for the accent when a theme with one is applied, and the only way the theme's colour
    /// shows or reaches the widget.
    /// </summary>
    public sealed class ThemeColorChoiceTests
    {
        [Fact]
        public void TheThemeEntryIsOfferedFirstOnlyWhileTheThemeGivesTheColour()
        {
            var choices = new[] { "windows", "blue" };
            Assert.Equal(new[] { ThemeColorChoice.Id, "windows", "blue" }, ThemeColorChoice.Offer(choices, themeGives: true));
            Assert.Equal(choices, ThemeColorChoice.Offer(choices, themeGives: false));
        }

        [Fact]
        public void TheThemesColourShowsOnlyWhereThePlayerPickedTheme()
        {
            Assert.True(ThemeColorChoice.Shows(ThemeColorChoice.Id, themeGives: true));
            Assert.False(ThemeColorChoice.Shows(ThemeColorChoice.Id, themeGives: false));
            Assert.False(ThemeColorChoice.Shows("blue", themeGives: true));
            Assert.False(ThemeColorChoice.Shows(null, themeGives: true));
        }

        [Fact]
        public void ApplyingAThemeWithAnAccentSelectsItsEntryAndOneWithoutLeavesThePlayersChoice()
        {
            Assert.Equal(ThemeColorChoice.Id, ThemeColorChoice.AccentAfterApply("blue", themeSetsAccent: true));
            Assert.Equal(ThemeColorChoice.Id, ThemeColorChoice.AccentAfterApply(null, themeSetsAccent: true));
            Assert.Equal("blue", ThemeColorChoice.AccentAfterApply("blue", themeSetsAccent: false));
            Assert.Null(ThemeColorChoice.AccentAfterApply(null, themeSetsAccent: false));
        }

        [Fact]
        public void TheWidgetIsSentOnlyTheThemeColoursThatShow()
        {
            Assert.Equal(new[] { "accent", "accentMuted", "accentDim", "focusRing" }, ThemeColorChoice.HeldBack(false, false).ToArray());
            Assert.Equal(new[] { "focusRing" }, ThemeColorChoice.HeldBack(true, false).ToArray());
            Assert.Equal(new[] { "accent", "accentMuted", "accentDim" }, ThemeColorChoice.HeldBack(false, true).ToArray());
            Assert.Empty(ThemeColorChoice.HeldBack(true, true));

            var values = TokenValues.From(LayoutParser.ParseTheme("theme.json",
                """{ "apiVersion": 1, "colors": { "accent": "#E0313B", "focusRing": "#FFFFFF", "text": "#F4F4F4" } }""",
                new List<LayoutProblem>())!.Tokens);
            var kept = values.Without(ThemeColorChoice.HeldBack(accentIsTheme: false, highlightIsTheme: true));
            Assert.Equal(new[] { "focusRing", "text" }, kept.ColorValues.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Same(values, values.Without(Array.Empty<string>()));
        }
    }
}
