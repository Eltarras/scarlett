using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>One element of another program's window, as a screen reader is told about it.</summary>
    /// <param name="Role">Its kind (oleacc.h's ROLE_SYSTEM_…).</param>
    /// <param name="State">STATE_SYSTEM_… bits.</param>
    /// <param name="Parent">The element it is in, by its place in the reading; -1 for the outermost.</param>
    internal readonly record struct ReadElement(int Role, string Name, int State, int Parent)
    {
        public const int PushButton = 43, StaticText = 41;
        private const int Unavailable = 0x1, Invisible = 0x8000;

        /// <summary>It is there and can be pressed.</summary>
        public bool Pressable => Role == PushButton && (State & (Unavailable | Invisible)) == 0;

        /// <summary>Its name, with the spaces a page adds around and inside it taken out.</summary>
        public string Label => Tidy(Name);

        public static string Tidy(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A question found in Steam's window: what it says, and its options as they are there.</summary>
    /// <param name="TitleAt">The element with the title.</param>
    /// <param name="Options">Each option's words, and the element that is its button.</param>
    /// <param name="Start">The option that loses nothing: the cursor starts on it.</param>
    internal sealed record FoundDialog(string Title, int TitleAt, string Text, IReadOnlyList<(string Label, int At)> Options, int Start);

    /// <summary>
    /// The questions of Steam's that are answered with one press, by the names of their texts, from Steam's own interface
    /// code (client of December 2026): which title, and which two buttons, the second always Cancel. The start waits for
    /// one of the two, so all options are there or none.
    ///
    /// Not here, and so always answered in Steam: the license, a product key and launch parameters (by rule), a game's own
    /// notice (its buttons aren't known), and the two where one of two saves or layouts is kept. Steam takes two presses
    /// for those, the row and then Continue, and Continue without a row ends the start.
    /// </summary>
    internal sealed record SteamDialog(string Title, string GoOn, string Cancel)
    {
        public static SteamDialog? For(SteamQuestion question) => question switch
        {
            SteamQuestion.SavesNotSynced => new("CloudSyncFailed_AppLaunch_Header", "CloudSyncFailed_AppLaunch_Continue", "CloudSyncFailed_Cancel"),
            SteamQuestion.SavesNotUploaded => new("CloudPendingOps_Header", "CloudPendingOps_Continue", "CloudPendingOps_Cancel"),
            SteamQuestion.OtherSession => new("LaunchApp_OtherSessionPlaying_Title", "LaunchApp_ContineLaunch", "Button_Cancel"), // so spelled by Steam
            SteamQuestion.SetupFailed => new("LaunchApp_InstallScript_Failed_Title", "LaunchApp_InstallScript_Failed_Continue", "Button_Cancel"),
            SteamQuestion.VrHeadset => new("Steam_OculusOnlyGameWarning_Title", "Button_OK", "Button_Cancel"),
            _ => null,
        };

        /// <summary>The names of every text these questions need.</summary>
        public static IEnumerable<string> Texts => Enum.GetValues<SteamQuestion>().Select(For).OfType<SteamDialog>().SelectMany(d => new[] { d.Title, d.GoOn, d.Cancel }).Distinct();

        /// <summary>
        /// The question in what was read of the window, or null: when a text of Steam's isn't known, when the title or a
        /// button isn't there, when more buttons are beside them, or when it could be more than one place.
        /// </summary>
        public FoundDialog? Find(IReadOnlyList<ReadElement> read, SteamTexts texts)
        {
            if (texts[Title] is not { } title || texts[GoOn] is not { } goOn || texts[Cancel] is not { } cancel) return null;
            (title, goOn, cancel) = (ReadElement.Tidy(title), ReadElement.Tidy(goOn), ReadElement.Tidy(cancel));
            if (title.Length == 0 || goOn.Length == 0 || cancel.Length == 0 || goOn == cancel) return null;

            FoundDialog? found = null;
            foreach (var beside in read.Select((e, at) => (Element: e, At: at)).Where(b => b.Element.Role == ReadElement.PushButton).GroupBy(b => b.Element.Parent))
            {
                var buttons = beside.ToList();
                if (buttons.Count != 2 || !buttons.All(b => b.Element.Pressable)) continue;
                int stop = buttons.FindIndex(b => b.Element.Label == cancel);
                if (stop < 0 || buttons[1 - stop].Element.Label != goOn) continue;
                // The title is the nearest one before the buttons, and what the question says is between them.
                int first = buttons[0].At, titleAt = -1;
                for (int i = first - 1; i >= 0 && titleAt < 0; i--)
                    if (read[i].Role == ReadElement.StaticText && read[i].Label == title) titleAt = i;
                if (titleAt < 0) continue;
                // Another dialog's buttons in between: that title isn't this question's.
                if (Enumerable.Range(titleAt, first - titleAt).Any(i => read[i].Pressable)) continue;
                if (found != null) return null;
                var says = Enumerable.Range(titleAt + 1, first - titleAt - 1).Where(i => read[i].Role == ReadElement.StaticText)
                    .Select(i => read[i].Label).Where(t => t.Length > 0);
                found = new FoundDialog(title, titleAt, string.Join('\n', says), buttons.Select(b => (b.Element.Label, b.At)).ToList(), stop);
            }
            return found;
        }
    }
}
