using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>What a row of Settings has at its right in Settings' own window.</summary>
    internal enum SettingControl
    {
        /// <summary>Words only.</summary>
        None,
        Switch,
        /// <summary>A button that drops its options down.</summary>
        Choice,
        Slider,
        /// <summary>The value between − and +.</summary>
        Steps,
        /// <summary>The whole card is pressed.</summary>
        Press,
        /// <summary>A button to the same row in full screen.</summary>
        FullScreen,
    }

    /// <summary>How Settings' own window (WindowSettingsPage) reads the rows full screen has. No XAML, so it can be tested.</summary>
    internal static class WindowSettingsRules
    {
        internal static SettingControl ControlOf(bool inFullScreen, bool fact, bool isSwitch, bool isPicker, bool hasFraction, bool adjusts, bool invokes) =>
            fact ? SettingControl.None
            : inFullScreen ? SettingControl.FullScreen
            : isSwitch ? SettingControl.Switch
            : isPicker ? SettingControl.Choice
            : adjusts && hasFraction ? SettingControl.Slider
            : adjusts ? SettingControl.Steps
            : invokes ? SettingControl.Press
            : SettingControl.None;

        /// <summary>A card's control goes under its words: it is wide, and would leave them a thin column beside it.</summary>
        internal static bool Under(double room, double control) => control > 120 && room - control < 260;

        /// <summary>Every word of the search is in the row's label, its description or its category's name, whatever its case or accents.</summary>
        internal static bool Matches(string search, string label, string? detail, string category)
        {
            var words = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 0 && words.All(word => Has(label, word) || Has(detail, word) || Has(category, word));
        }

        private static bool Has(string? text, string word) => text != null
            && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

        /// <summary>
        /// The rows full screen presses to get to the page the window is on: each page was opened by a row of the page before
        /// (<paramref name="openedBy"/>, null where it opened by itself). Pressing a switch or a question's answer again
        /// would do it a second time, so the way ends before the first page no plain row opened;
        /// <paramref name="whole"/> says whether it got to the last.
        /// </summary>
        internal static IReadOnlyList<string> Way(IReadOnlyList<string?> openedBy, out bool whole)
        {
            var way = openedBy.TakeWhile(label => label != null).Select(label => label!).ToList();
            whole = way.Count == openedBy.Count;
            return way;
        }
    }
}
