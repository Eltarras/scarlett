using Scarlett.Controls;
using Scarlett.Services;
using System;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings as its rows and pages know it, wherever it is drawn: full screen (<see cref="SettingsView"/>) or in the
    /// window of its own beside Scarlett's window (<see cref="ISettingsWindow"/>). Only one is open at a time.
    /// </summary>
    internal interface ISettingsView
    {
        /// <summary>The page on top: a category's, or one opened from its rows.</summary>
        PadPanel ActivePage { get; }

        /// <summary>Drawn as the hub's tiles.</summary>
        bool IsHub { get; }

        SettingsView.Position Where();

        /// <summary>A page over the one showing.</summary>
        void Push(PadPanel panel, string name, string? detail = null, bool wide = false);

        void Back();

        /// <summary>The rows showing read their values again.</summary>
        void Refresh();

        /// <summary>The categories and rows are built again.</summary>
        void Rebuild();
    }

    /// <summary>Settings in a window of its own (Pages/WindowSettingsPage.cs): what the shell shows there instead of over full screen's page.</summary>
    internal interface ISettingsWindow : ISettingsView
    {
        event Action? WindowClosed;

        void GoTo(SettingsView.Position place);

        /// <summary>Back to the category, every page opened from it closed.</summary>
        void ToTop();

        void Say(string text, NoticeKind kind);

        void HideNotice();

        /// <param name="other">A second way to say yes.</param>
        void Ask(string title, string question, string yes, string no, Action then, (string Label, Action Run)? other = null);

        /// <summary>A box to type in (<see cref="TextEntry"/>); it stays open when <paramref name="save"/> gives false.</summary>
        void Type(string title, string hint, string? current, Func<string?, Task<bool>> save, bool multiline);
    }
}
