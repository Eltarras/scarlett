using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// One screen of the launcher (a tab now; panels, the game page and the menus as they move out of ShellPage). It
    /// keeps its own state and reaches the rest of Scarlett only through <see cref="IShellHost"/> and the shared stores.
    /// </summary>
    internal interface ISurface
    {
        /// <summary>Stable: "home", "library", "game-pass", "store", "friends", …</summary>
        string Id { get; }

        FrameworkElement View { get; }

        /// <summary>The screen comes up (also when it was already showing and its tab is chosen again).</summary>
        void Activate();

        /// <summary>Another screen took its place.</summary>
        void Deactivate();

        /// <summary>A controller press while this screen has the cursor. True when it used it.</summary>
        bool HandleInput(PadButton button);

        /// <summary>The footer's button hints for this screen (before ≡ Options and ⧉ System, which are the shell's).</summary>
        void AddHints(List<(string Glyph, string Label)> hints);

        /// <summary>Redraws the focus ring: the cursor moved between the header and the content, or to another screen.</summary>
        void RefreshFocus();

        /// <summary>What has the cursor, by logical ID, so a theme swap or a resume can put it back. Null when nothing does.</summary>
        string? FocusId { get; }
    }

    /// <summary>What the shell offers its screens. Implemented by ShellPage until phase 2 leaves only the frame there.</summary>
    internal interface IShellHost
    {
        /// <summary>The screen is the one showing.</summary>
        bool IsShowing(ISurface surface);

        /// <summary>The screen is showing and the cursor is in its content (not the header).</summary>
        bool HasFocus(ISurface surface);

        void UpdateFooter();

        /// <summary>Back to Home.</summary>
        void GoHome();

        /// <summary>The content can't move further that way: the cursor goes to the header (Up).</summary>
        void LeaveContent(PadButton button);

        /// <summary>A game by its name: its page when it's in the library, its store page otherwise.</summary>
        void OpenTitle(string title);

        LibraryEntry? EntryForTitle(string title);

        /// <summary>Home's square tile art for a game, loaded into the given tile.</summary>
        Task LoadSquareArtAsync(Game game, Grid tile);

        void OpenUri(string uri);
    }

    /// <summary>
    /// The screens on top of each other: a tab at the bottom, anything opened over it above. Input goes to the top and
    /// falls through until one uses it. Only the tab level is here so far: panels, the game page, media and the game
    /// menu still have their own checks in ShellPage.OnPad, and are pushed here as each one moves out.
    /// </summary>
    internal sealed class SurfaceStack
    {
        private readonly List<ISurface> _over = new();

        /// <summary>The tab showing.</summary>
        public ISurface? Base { get; private set; }

        public ISurface? Top => _over.Count > 0 ? _over[^1] : Base;

        /// <summary>A tab takes the bottom; the one it replaces is deactivated.</summary>
        public void SetBase(ISurface surface)
        {
            if (ReferenceEquals(Base, surface)) return;
            var old = Base;
            Base = surface;
            old?.Deactivate();
        }

        public void Push(ISurface surface)
        {
            _over.Add(surface);
            surface.Activate();
        }

        /// <summary>Takes a screen off, wherever it is above the tab.</summary>
        public void Remove(ISurface surface)
        {
            if (_over.Remove(surface)) surface.Deactivate();
        }

        /// <summary>The press goes to the top screen first, then down. True when one used it.</summary>
        public bool Route(PadButton button)
        {
            for (int i = _over.Count - 1; i >= 0; i--)
                if (_over[i].HandleInput(button)) return true;
            return Base?.HandleInput(button) ?? false;
        }
    }

    /// <summary>
    /// A tab still built into ShellPage, until it moves into its own surface (phase 2 moves them one at a time). Its
    /// focus ring is still drawn by ShellPage.RefreshFocusVisuals.
    /// </summary>
    internal sealed class LegacyTab : ISurface
    {
        private readonly Action<PadButton> _input;
        private readonly Action<List<(string Glyph, string Label)>> _hints;
        private readonly Action? _activate;

        public LegacyTab(string id, FrameworkElement view, Action<PadButton> input, Action<List<(string Glyph, string Label)>> hints, Action? activate = null)
        {
            Id = id;
            View = view;
            _input = input;
            _hints = hints;
            _activate = activate;
        }

        public string Id { get; }
        public FrameworkElement View { get; }
        public string? FocusId => null;
        public void Activate() => _activate?.Invoke();
        public void Deactivate() { }
        public bool HandleInput(PadButton button) { _input(button); return true; }
        public void AddHints(List<(string Glyph, string Label)> hints) => _hints(hints);
        public void RefreshFocus() { }
    }
}
