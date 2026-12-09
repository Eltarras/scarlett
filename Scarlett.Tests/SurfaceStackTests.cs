using Scarlett.Services;
using Scarlett.Surfaces;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SurfaceStackTests
    {
        /// <summary>A screen that writes down what the stack asks of it, and uses the presses it's told to.</summary>
        private sealed class Screen : IStackedSurface
        {
            private readonly string _name;
            private readonly List<string> _log;
            public bool Uses = true;

            public Screen(string name, List<string> log)
            {
                _name = name;
                _log = log;
            }

            public void Activate() => _log.Add(_name + " up");
            public void Deactivate() => _log.Add(_name + " down");
            public void RefreshFocus() => _log.Add(_name + " focus");

            public bool HandleInput(PadButton button)
            {
                _log.Add($"{_name} {button}");
                return Uses;
            }
        }

        [Fact]
        public void ATabIsTheBaseAndGetsTheInput()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            stack.SetBase(home);

            Assert.Same(home, stack.Base);
            Assert.Same(home, stack.Top);
            Assert.False(stack.Covered);
            Assert.True(stack.Route(PadButton.A));
            Assert.Equal(new[] { "home A" }, log);
        }

        [Fact]
        public void AnotherTabDeactivatesTheOldOne()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            stack.SetBase(home);
            stack.SetBase(home);
            stack.SetBase(new Screen("library", log));
            Assert.Equal(new[] { "home down" }, log);
        }

        [Fact]
        public void AnOverlayGetsTheInputFirst()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            var page = new Screen("page", log);
            stack.SetBase(home);
            stack.Push(page);

            Assert.True(stack.Covered);
            Assert.Same(page, stack.Top);
            Assert.Same(home, stack.Base);
            Assert.True(stack.Route(PadButton.B));
            Assert.Equal(new[] { "page up", "page B" }, log);

            // A press the overlay doesn't use falls through to the tab.
            log.Clear();
            page.Uses = false;
            Assert.True(stack.Route(PadButton.LB));
            Assert.Equal(new[] { "page LB", "home LB" }, log);
        }

        [Fact]
        public void PushingAnOpenOverlayAgainChangesNothing()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            stack.SetBase(new Screen("home", log));
            var page = new Screen("page", log);
            var media = new Screen("media", log);
            stack.Push(page);
            stack.Push(media);
            stack.Push(page);

            Assert.Same(media, stack.Top);
            Assert.Equal(new[] { "page up", "media up" }, log);
        }

        [Fact]
        public void ClosingTheTopOverlayGivesTheCursorBackBelow()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            var page = new Screen("page", log);
            var media = new Screen("media", log);
            stack.SetBase(home);
            stack.Push(page);
            stack.Push(media);
            log.Clear();

            stack.Remove(media);
            Assert.Equal(new[] { "media down", "page focus" }, log);
            Assert.Same(page, stack.Top);

            log.Clear();
            stack.Remove(page);
            Assert.Equal(new[] { "page down", "home focus" }, log);
            Assert.False(stack.Covered);
            Assert.Same(home, stack.Top);
        }

        [Fact]
        public void ClosingAnOverlayUnderAnotherLeavesTheTopAlone()
        {
            // The game page closes while its media viewer is open: the viewer keeps the cursor and the input.
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            var page = new Screen("page", log);
            var media = new Screen("media", log);
            stack.SetBase(home);
            stack.Push(page);
            stack.Push(media);
            log.Clear();

            stack.Remove(page);
            Assert.Equal(new[] { "page down" }, log);
            Assert.Same(media, stack.Top);
            Assert.True(stack.Covered);

            log.Clear();
            stack.Route(PadButton.B);
            Assert.Equal(new[] { "media B" }, log);
        }

        [Fact]
        public void RemovingWhatIsNotOpenDoesNothing()
        {
            var log = new List<string>();
            var stack = new SurfaceStack();
            var home = new Screen("home", log);
            stack.SetBase(home);
            stack.Remove(new Screen("page", log));
            stack.Remove(home);
            Assert.Empty(log);
            Assert.Same(home, stack.Base);
        }
    }
}
