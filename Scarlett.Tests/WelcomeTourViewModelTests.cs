using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class WelcomeTourViewModelTests
    {
        private sealed class Harness
        {
            public bool HasGame = true;
            public readonly List<string> Pressed = new();
            public bool MenuOpens = true;
            public readonly WelcomeTourViewModel Model;

            public Harness()
            {
                Model = new WelcomeTourViewModel(() => HasGame, id =>
                {
                    Pressed.Add(id);
                    return id != WelcomeTourViewModel.OpenMenu || MenuOpens;
                });
            }

            /// <summary>Starts the tour and arrives at its first stop, as the view does.</summary>
            public Harness Started(bool withMenu = true)
            {
                Model.Start(withMenu);
                Model.Enter();
                return this;
            }

            /// <summary>On to the next stop, as the view does.</summary>
            public void Next()
            {
                Model.Advance();
                Model.Enter();
            }
        }

        private static readonly TourStop[] AllStops =
        {
            TourStop.Welcome, TourStop.Browse, TourStop.Options, TourStop.CloseOptions, TourStop.System, TourStop.CloseSystem,
            TourStop.Library, TourStop.BackHome, TourStop.QuickResume, TourStop.GameMenu, TourStop.GameMenuPreview, TourStop.Done,
        };

        [Fact]
        public void TheContractIdsNeverChange()
        {
            // A theme's layout binds to these (phase 4): a renamed ID would break every theme that uses it.
            var model = new Harness().Model;
            Assert.Equal(new[] { "tour.button", "tour.progress", "tour.stop", "tour.stops", "tour.target" },
                model.FeedIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(new[] { "tour.next", "tour.open-menu", "tour.skip" },
                model.ActionIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(
                new[] { "welcome", "browse", "options", "close-options", "system", "close-system", "library", "back-home",
                    "quick-resume", "game-menu", "game-menu-preview", "done" },
                AllStops.Select(WelcomeTourViewModel.StopId));
            Assert.Equal(
                new[] { "home.row", "home.options", "panel", "header.system", "gamemenu.sidebar", "header.tabs", "library",
                    "home.quick-resume" },
                new[] { WelcomeTourViewModel.RowTarget, WelcomeTourViewModel.OptionsTarget, WelcomeTourViewModel.PanelTarget,
                    WelcomeTourViewModel.SystemTarget, WelcomeTourViewModel.SidebarTarget, WelcomeTourViewModel.TabsTarget,
                    WelcomeTourViewModel.LibraryTarget, WelcomeTourViewModel.QuickResumeTarget });
        }

        [Fact]
        public void TheStopsComeInOrderWithTheMenusTwoWhereItCanBeShown()
        {
            var h = new Harness().Started(withMenu: true);
            Assert.Equal(AllStops, h.Model.Stops);
            Assert.Equal(AllStops.Select(WelcomeTourViewModel.StopId), (IEnumerable<string>)h.Model.Read(WelcomeTourViewModel.StopsFeed)!);

            var plain = new Harness().Started(withMenu: false);
            Assert.Equal(AllStops.Where(s => s is not (TourStop.GameMenu or TourStop.GameMenuPreview)), plain.Model.Stops);
        }

        [Fact]
        public void ItStartsAtTheWelcome()
        {
            var h = new Harness();
            Assert.False(h.Model.Running);
            Assert.Null(h.Model.FocusId);
            Assert.Null(h.Model.Read(WelcomeTourViewModel.StopFeed));

            h.Started();
            Assert.True(h.Model.Running);
            Assert.Equal(TourStop.Welcome, h.Model.Stop);
            Assert.Equal("tour.welcome", h.Model.FocusId);
            Assert.Equal("welcome", h.Model.Read(WelcomeTourViewModel.StopFeed));
            Assert.Equal((1, 12), h.Model.Progress);
        }

        [Fact]
        public void EachStopPointsAtItsPartOfTheScreenAndItsButton()
        {
            var h = new Harness().Started();
            var targets = new List<string?>();
            var buttons = new List<string?>();
            while (true)
            {
                targets.Add(h.Model.Target);
                buttons.Add(h.Model.Button);
                if (!h.Model.HasNext) break;
                h.Next();
            }
            Assert.Equal(new string?[] { null, "home.row", "home.options", "panel", "header.system", "gamemenu.sidebar",
                "header.tabs", "library", "home.quick-resume", null, null, null }, targets);
            Assert.Equal(new string?[] { null, null, "Menu", null, "View", null, null, null, null, "CommandCenter", null, null },
                buttons);
        }

        [Fact]
        public void WithNoGameTheOptionsStopsArePassedOver()
        {
            var h = new Harness { HasGame = false }.Started();
            Assert.Equal((1, 10), h.Model.Progress);
            h.Next();
            Assert.Equal(TourStop.Browse, h.Model.Stop);
            h.Next();
            Assert.Equal(TourStop.System, h.Model.Stop);
            Assert.Equal((3, 10), h.Model.Progress);
            Assert.False(h.Model.Applies(TourStop.Options));
            Assert.False(h.Model.Applies(TourStop.CloseOptions));
            Assert.True(h.Model.Applies(TourStop.System));
        }

        [Fact]
        public void TheCountFollowsTheStopsShown()
        {
            var h = new Harness().Started(withMenu: false);
            var seen = new List<(int, int)> { h.Model.Progress };
            while (h.Model.HasNext)
            {
                h.Next();
                seen.Add(h.Model.Progress);
            }
            Assert.Equal(Enumerable.Range(1, 10).Select(i => (i, 10)), seen);
            Assert.Equal(TourStop.Done, h.Model.Stop);
        }

        [Fact]
        public void TheLastStopHasNoNext()
        {
            var h = new Harness().Started();
            while (h.Model.HasNext) h.Next();
            Assert.Equal(TourStop.Done, h.Model.Stop);
            h.Model.Advance();
            Assert.Equal(TourStop.Done, h.Model.Stop);
        }

        [Fact]
        public void OnlyTheStopsButtonsGoThroughToTheLauncher()
        {
            var h = new Harness().Started();
            // The welcome holds everything back (A moves on in the view).
            Assert.DoesNotContain(Enum.GetValues<PadButton>(), b => h.Model.Allows(b));

            h.Next();
            Assert.Equal(TourStop.Browse, h.Model.Stop);
            Assert.True(h.Model.Allows(PadButton.Left));
            Assert.True(h.Model.Allows(PadButton.Right));
            Assert.False(h.Model.Allows(PadButton.A));
            Assert.False(h.Model.Allows(PadButton.RB));

            h.Next();
            Assert.True(h.Model.Allows(PadButton.Menu));
            Assert.False(h.Model.Allows(PadButton.View));

            h.Next();
            Assert.True(h.Model.Allows(PadButton.B));
            Assert.True(h.Model.Allows(PadButton.Down));
            Assert.False(h.Model.Allows(PadButton.A));

            h.Next();
            Assert.Equal(TourStop.System, h.Model.Stop);
            Assert.True(h.Model.Allows(PadButton.View));

            h.Next();
            // In the menu: look around its list and tabs, but A and Left / Right would change things.
            Assert.True(h.Model.Allows(PadButton.RB));
            Assert.True(h.Model.Allows(PadButton.B));
            Assert.False(h.Model.Allows(PadButton.A));
            Assert.False(h.Model.Allows(PadButton.Left));

            h.Next();
            Assert.Equal(TourStop.Library, h.Model.Stop);
            Assert.True(h.Model.Allows(PadButton.RB));
            Assert.False(h.Model.Allows(PadButton.LB));

            h.Next();
            Assert.True(h.Model.Allows(PadButton.LB));
            Assert.True(h.Model.Allows(PadButton.B));
            Assert.False(h.Model.Allows(PadButton.RB));
            Assert.False(h.Model.Allows(PadButton.A));

            h.Next();
            Assert.Equal(TourStop.QuickResume, h.Model.Stop);
            Assert.DoesNotContain(Enum.GetValues<PadButton>(), b => h.Model.Allows(b));
        }

        [Fact]
        public void MovesCountFromEachStop()
        {
            var h = new Harness().Started();
            h.Next();
            h.Model.Moved();
            h.Model.Moved();
            Assert.Equal(2, h.Model.Moves);
            h.Next();
            Assert.Equal(0, h.Model.Moves);
        }

        [Fact]
        public void TheActionsRunOnlyWhileTheTourRuns()
        {
            var h = new Harness();
            Assert.False(h.Model.Run(WelcomeTourViewModel.Next));
            Assert.False(h.Model.Run(WelcomeTourViewModel.Skip));
            Assert.Empty(h.Pressed);

            h.Started();
            Assert.True(h.Model.Run(WelcomeTourViewModel.Next));
            Assert.True(h.Model.Run(WelcomeTourViewModel.Skip));
            Assert.Equal(new[] { "tour.next", "tour.skip" }, h.Pressed);

            h.Model.End();
            Assert.False(h.Model.Running);
            Assert.Null(h.Model.FocusId);
            Assert.False(h.Model.Run(WelcomeTourViewModel.Next));
        }

        [Fact]
        public void TheMenusPreviewOpensOnlyAtItsStops()
        {
            var h = new Harness().Started();
            Assert.False(h.Model.Run(WelcomeTourViewModel.OpenMenu));
            while (h.Model.Stop != TourStop.GameMenu) h.Next();
            Assert.True(h.Model.Run(WelcomeTourViewModel.OpenMenu));
            h.MenuOpens = false;
            Assert.False(h.Model.Run(WelcomeTourViewModel.OpenMenu));
            h.Next();
            h.MenuOpens = true;
            Assert.True(h.Model.Run(WelcomeTourViewModel.OpenMenu)); // at the preview: closes it
            Assert.Equal(new[] { "tour.open-menu", "tour.open-menu", "tour.open-menu" }, h.Pressed);
        }

        [Fact]
        public void ARestartBeginsAgainAtTheWelcome()
        {
            var h = new Harness().Started();
            h.Next();
            h.Next();
            h.Model.End();
            h.Started(withMenu: false);
            Assert.Equal(TourStop.Welcome, h.Model.Stop);
            Assert.Equal(10, h.Model.Stops.Count);
        }
    }
}
