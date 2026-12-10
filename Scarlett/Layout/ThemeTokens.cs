using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>
    /// The token values a loaded theme gives (theme.json's <c>colors</c>, <c>type</c>, <c>radii</c>, <c>durations</c> and
    /// <c>measures</c>), read into numbers: colors as ARGB, everything else in pixels or milliseconds. Only values the
    /// validator accepts are kept, so a bad one is never applied. Free of XAML; the app applies them
    /// (Layout/Rendering/PackageTokens.cs).
    /// </summary>
    internal sealed class TokenValues
    {
        /// <summary>
        /// The tokens applied when a theme is applied, in this step: the ones Scarlett already changes while it runs (the
        /// accent family and the highlight, through the same path as the player's own color choices). Every other token a
        /// package sets is valid but not applied until the shell is drawn from its layout.
        /// </summary>
        public static readonly IReadOnlyList<string> AppliedNow = new[] { "accent", "accentMuted", "accentDim", "focusRing" };

        public static readonly TokenValues None = new(new Dictionary<string, uint>(), new Dictionary<string, double>());

        /// <summary>Color tokens by name, as ARGB.</summary>
        public IReadOnlyDictionary<string, uint> ColorValues { get; }

        /// <summary>Type sizes, radii and measures in pixels and durations in milliseconds, by name.</summary>
        public IReadOnlyDictionary<string, double> Numbers { get; }

        private TokenValues(IReadOnlyDictionary<string, uint> colors, IReadOnlyDictionary<string, double> numbers)
        {
            ColorValues = colors;
            Numbers = numbers;
        }

        /// <summary>Reads a theme's merged token sections, keeping the values that are valid for their token.</summary>
        public static TokenValues From(IReadOnlyDictionary<string, IReadOnlyDictionary<string, LayoutValue>> sections)
        {
            var colors = new Dictionary<string, uint>(StringComparer.Ordinal);
            var numbers = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (section, tokens) in sections)
            {
                if (!LayoutCatalog.TokenSections.TryGetValue(section, out var kind)) continue;
                foreach (var (name, value) in tokens)
                {
                    if (!LayoutCatalog.Tokens.TryGetValue(name, out var tokenKind) || tokenKind != kind) continue;
                    if (kind == TokenKind.Color)
                    {
                        if (value.IsString && LayoutValues.TryParseColor(value.Text, out uint argb)) colors[name] = argb;
                    }
                    else if (value.IsNumber && value.Number >= 0 && double.IsFinite(value.Number))
                    {
                        numbers[name] = value.Number;
                    }
                }
            }
            return colors.Count == 0 && numbers.Count == 0 ? None : new TokenValues(colors, numbers);
        }

        /// <summary>The color a token is given, when it is.</summary>
        public uint? Color(string name) => ColorValues.TryGetValue(name, out var argb) ? argb : null;

        /// <summary>The tokens this theme sets that aren't applied yet, by name, in a stable order.</summary>
        public List<string> NotAppliedYet()
        {
            var names = new List<string>();
            foreach (var name in ColorValues.Keys)
                if (!IsAppliedNow(name)) names.Add(name);
            names.AddRange(Numbers.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        public static bool IsAppliedNow(string name)
        {
            foreach (var applied in AppliedNow)
                if (applied == name) return true;
            return false;
        }
    }
}
