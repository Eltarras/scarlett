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
    /// The screens on top of each other: a tab at the bottom, anything opened over it above. Input goes to the top and
    /// falls through until one uses it. Overlays move in one at a time: the game page and its media viewer are here; panels
    /// and the game menu still have their own checks in ShellPage.OnPad, ahead of the stack.
    /// </summary>
    internal sealed class SurfaceStack
    {
        private readonly List<IStackedSurface> _over = new();

        /// <summary>The tab showing.</summary>
        public IStackedSurface? Base { get; private set; }

        public IStackedSurface? Top => _over.Count > 0 ? _over[^1] : Base;

        /// <summary>Something is open over the tab.</summary>
        public bool Covered => _over.Count > 0;

        /// <summary>A tab takes the bottom; the one it replaces is deactivated. What's open over it stays.</summary>
        public void SetBase(IStackedSurface surface)
        {
            if (ReferenceEquals(Base, surface)) return;
            var old = Base;
            Base = surface;
            old?.Deactivate();
        }

        /// <summary>A screen opens on top. One already open stays where it is (a game page opened again for another game).</summary>
        public void Push(IStackedSurface surface)
        {
            if (_over.Contains(surface)) return;
            _over.Add(surface);
            surface.Activate();
        }

        /// <summary>Takes a screen off, wherever it is above the tab. When it was on top, the screen now on top gets the cursor back.</summary>
        public void Remove(IStackedSurface surface)
        {
            bool top = _over.Count > 0 && ReferenceEquals(_over[^1], surface);
            if (!_over.Remove(surface)) return;
            surface.Deactivate();
            if (top) Top?.RefreshFocus();
        }

        /// <summary>The press goes to the top screen first, then down. True when one used it.</summary>
        public bool Route(PadButton button)
        {
            for (int i = _over.Count - 1; i >= 0; i--)
                if (_over[i].HandleInput(button)) return true;
            return Base?.HandleInput(button) ?? false;
        }
    }
}
