using Scarlett.Services;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What the surface stack drives in a screen (<see cref="ISurface"/> without its view, so the stack is tested without
    /// WinUI).
    /// </summary>
    internal interface IStackedSurface
    {
        /// <summary>The screen comes up (also when it was already showing and its tab is chosen again).</summary>
        void Activate();

        /// <summary>Another screen took its place, or it closed.</summary>
        void Deactivate();

        /// <summary>A controller press while this screen has the cursor. True when it used it.</summary>
        bool HandleInput(PadButton button);

        /// <summary>
        /// Redraws the focus ring: the cursor moved between the header and the content, or to another screen (also back to
        /// this one, when the screen over it closed).
        /// </summary>
        void RefreshFocus();
    }

    /// <summary>
    /// The screens on top of each other: a tab at the bottom, anything opened over it above (the game page, its media
    /// viewer, the game menu), and the panels over everything while one is open. Input goes to the top and falls through
    /// until one uses it.
    /// </summary>
    internal sealed class SurfaceStack
    {
        private readonly List<IStackedSurface> _over = new();

        /// <summary>The tab showing.</summary>
        public IStackedSurface? Base { get; private set; }

        /// <summary>
        /// The panels (Settings, ≡ Options, confirmations, pickers and the other side panels) while one is open: above every
        /// screen, whatever opens after them, so they have the controller first. One opened from the game menu sits over the
        /// menu, and the menu has the controller again once it closes. Null while no panel is open.
        /// </summary>
        public IStackedSurface? Panels { get; private set; }

        /// <summary>The screen on top of the others, under the panels.</summary>
        private IStackedSurface? TopScreen => _over.Count > 0 ? _over[^1] : Base;

        public IStackedSurface? Top => Panels ?? TopScreen;

        /// <summary>Something is open over the tab: a screen or a panel.</summary>
        public bool Covered => Panels != null || _over.Count > 0;

        /// <summary>The screen is on the stack: the tab, something open over it, or the panels.</summary>
        public bool Contains(IStackedSurface surface) =>
            ReferenceEquals(Base, surface) || ReferenceEquals(Panels, surface) || _over.Contains(surface);

        /// <summary>A tab takes the bottom; the one it replaces is deactivated. What's open over it stays.</summary>
        public void SetBase(IStackedSurface surface)
        {
            if (ReferenceEquals(Base, surface)) return;
            var old = Base;
            Base = surface;
            old?.Deactivate();
        }

        /// <summary>
        /// A screen opens over the others (under the panels, when one is open). One already open stays where it is (a game
        /// page opened again for another game).
        /// </summary>
        public void Push(IStackedSurface surface)
        {
            if (_over.Contains(surface)) return;
            _over.Add(surface);
            surface.Activate();
        }

        /// <summary>
        /// Takes a screen off, wherever it is above the tab. When it was the top screen, the screen now on top gets the
        /// cursor back (under any panel: panels draw their own).
        /// </summary>
        public void Remove(IStackedSurface surface)
        {
            bool top = _over.Count > 0 && ReferenceEquals(_over[^1], surface);
            if (!_over.Remove(surface)) return;
            surface.Deactivate();
            if (top) TopScreen?.RefreshFocus();
        }

        /// <summary>The first panel opened: the panels go over every screen.</summary>
        public void OpenPanels(IStackedSurface panels)
        {
            if (ReferenceEquals(Panels, panels)) return;
            Panels = panels;
            panels.Activate();
        }

        /// <summary>
        /// The last panel closed. The screen under them keeps the cursor and the ring it had (a panel never moves them), so
        /// nothing is redrawn; the shell gives it the keyboard focus back.
        /// </summary>
        public void ClosePanels(IStackedSurface panels)
        {
            if (!ReferenceEquals(Panels, panels)) return;
            Panels = null;
            panels.Deactivate();
        }

        /// <summary>The press goes to the panels first, then to the top screen, then down. True when one used it.</summary>
        public bool Route(PadButton button)
        {
            if (Panels?.HandleInput(button) == true) return true;
            for (int i = _over.Count - 1; i >= 0; i--)
                if (_over[i].HandleInput(button)) return true;
            return Base?.HandleInput(button) ?? false;
        }
    }
}
