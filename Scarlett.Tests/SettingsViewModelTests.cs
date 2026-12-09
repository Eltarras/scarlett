using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SettingsViewModelTests
    {
        private static readonly string[] Rail = SettingsViewModel.Order(hub: false).ToArray();
        private static readonly string[] Hub = SettingsViewModel.Order(hub: true).ToArray();

        /// <summary>Holds no row anywhere: Settings opened at a category, or at the top.</summary>
        private static bool NoRows(int index, string row) => false;

        [Fact]
        public void TheContractIdsNeverChange()
        {
            // A theme's layout binds to these (phase 4): a renamed ID would break every theme that uses it.
            var model = new SettingsViewModel();
            Assert.Equal(new[] { "settings.categories", "settings.category", "settings.layout" },
                model.FeedIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(new[] { "settings.category.next", "settings.category.previous", "settings.category.select" },
                model.ActionIds.OrderBy(id => id, StringComparer.Ordinal));
            // The categories' IDs: Settings opened at a place (Storage to free space, Controller on the Desktop map) and a
            // layout switch find their category by them.
            Assert.Equal(
                new[] { "home", "performance", "inGame", "overlay", "quickResume", "sleep", "library", "storage", "accounts",
                    "controller", "desktopControlsSettings", "system", "updates" },
                new[] { SettingsViewModel.HomeId, SettingsViewModel.PerformanceId, SettingsViewModel.InGameId, SettingsViewModel.OverlayId,
                    SettingsViewModel.QuickResumeId, SettingsViewModel.SleepId, SettingsViewModel.LibraryId, SettingsViewModel.StorageId,
                    SettingsViewModel.AccountsId, SettingsViewModel.ControllerId, SettingsViewModel.DesktopControlsId,
                    SettingsViewModel.SystemId, SettingsViewModel.UpdatesId });
        }

        [Fact]
        public void TheRailListsTwelveCategoriesWithSleepInQuickResume()
        {
            Assert.Equal(
                new[] { "home", "performance", "inGame", "overlay", "quickResume", "library", "storage", "accounts", "controller",
                    "desktopControlsSettings", "system", "updates" },
                Rail);
        }

        [Fact]
        public void TheHubHasThirteenTilesWithSleepOfItsOwn()
        {
            Assert.Equal(
                new[] { "home", "quickResume", "sleep", "inGame", "overlay", "performance", "controller", "desktopControlsSettings",
                    "library", "storage", "accounts", "system", "updates" },
                Hub);
            // The same categories as the rail, Sleep aside.
            Assert.Equal(Rail.OrderBy(id => id), Hub.Where(id => id != SettingsViewModel.SleepId).OrderBy(id => id));
        }

        [Fact]
        public void SleepIsQuickResumeInTheRail()
        {
            Assert.Equal("quickResume", SettingsViewModel.InLayout("sleep", hub: false));
            Assert.Equal("sleep", SettingsViewModel.InLayout("sleep", hub: true));
            Assert.Equal("storage", SettingsViewModel.InLayout("storage", hub: false));
            Assert.Null(SettingsViewModel.InLayout(null, hub: false));
        }

        [Fact]
        public void ItOpensAtTheTopWithNoPlaceAsked()
        {
            var model = new SettingsViewModel();
            Assert.Null(model.Selected);
            Assert.Null(model.FocusId);

            Assert.Equal(0, model.Open(hub: false, Rail, null, null, NoRows));
            Assert.Equal("home", model.Selected);
            Assert.Equal(0, model.SelectedIndex);
            Assert.Equal("settings.home", model.FocusId);
            Assert.Equal("rail", model.Read(SettingsViewModel.LayoutFeed));
            Assert.Equal(Rail, (IReadOnlyList<string>)model.Read(SettingsViewModel.CategoriesFeed)!);
            Assert.Equal("home", model.Read(SettingsViewModel.CategoryFeed));
        }

        [Fact]
        public void ItOpensAtTheCategoryAskedFor()
        {
            var model = new SettingsViewModel();
            Assert.Equal(Array.IndexOf(Hub, "storage"), model.Open(hub: true, Hub, "storage", null, NoRows));
            Assert.Equal("storage", model.Selected);
            Assert.True(model.Hub);
            Assert.Equal("hub", model.Read(SettingsViewModel.LayoutFeed));

            // One that isn't shown (nothing in it here): the top.
            Assert.Equal(0, model.Open(hub: false, Rail, "sleep", null, NoRows));
            Assert.Equal("home", model.Selected);
        }

        [Fact]
        public void ItOpensWhereTheRowAskedForIs()
        {
            // The other layout's place: the row's own category first, then any category holding it, then the ID alone.
            var rows = new Dictionary<string, string[]>
            {
                ["quickResume"] = new[] { "Position", "Enhanced sleep" },
                ["sleep"] = new[] { "Enhanced sleep" },
                ["system"] = new[] { "Language" },
            };
            bool Holds(IReadOnlyList<string> shown, int index, string row) =>
                rows.TryGetValue(shown[index], out var labels) && labels.Contains(row);
            var model = new SettingsViewModel();

            Assert.Equal(Array.IndexOf(Hub, "sleep"), model.Open(hub: true, Hub, "sleep", "Enhanced sleep", (i, row) => Holds(Hub, i, row)));
            Assert.Equal("sleep", model.Selected);

            // In the rail, Sleep's rows are in Quick Resume.
            Assert.Equal(Array.IndexOf(Rail, "quickResume"), model.Open(hub: false, Rail, "quickResume", "Enhanced sleep", (i, row) => Holds(Rail, i, row)));
            Assert.Equal(Array.IndexOf(Rail, "system"), model.Open(hub: false, Rail, "home", "Language", (i, row) => Holds(Rail, i, row)));
            // A row no category holds: the category asked for.
            Assert.Equal(Array.IndexOf(Rail, "library"), model.Open(hub: false, Rail, "library", "Gone", (i, row) => Holds(Rail, i, row)));
        }

        [Fact]
        public void ARebuildKeepsTheCategoryOpenByItsId()
        {
            var model = new SettingsViewModel();
            model.Open(hub: false, Rail, "storage", null, NoRows);

            // A category before it became empty: Storage moves up a place, and stays open.
            var fewer = Rail.Where(id => id != "overlay").ToArray();
            var (index, kept) = model.Rebuilt(fewer);
            Assert.True(kept);
            Assert.Equal(Array.IndexOf(fewer, "storage"), index);
            Assert.Equal("storage", model.Selected);
            Assert.Equal(fewer, model.Categories);
        }

        [Fact]
        public void ARebuildWithoutTheCategoryOpensTheOneNowAtItsPlace()
        {
            var model = new SettingsViewModel();
            model.Open(hub: true, Hub, "sleep", null, NoRows);
            int place = model.SelectedIndex;

            // The Sleep rows stop applying (another device profile): the tile after it takes its place.
            var without = Hub.Where(id => id != "sleep").ToArray();
            var (index, kept) = model.Rebuilt(without);
            Assert.False(kept);
            Assert.Equal(place, index);
            Assert.Equal(without[place], model.Selected);

            // The last category gone: the one now last.
            model.Open(hub: false, Rail, "updates", null, NoRows);
            var shorter = Rail.Take(Rail.Length - 1).ToArray();
            (index, kept) = model.Rebuilt(shorter);
            Assert.False(kept);
            Assert.Equal(shorter.Length - 1, index);
            Assert.Equal("system", model.Selected);
        }

        [Fact]
        public void LbAndRbGoRoundFromTheEnds()
        {
            var moved = new List<int>();
            var model = new SettingsViewModel { Moved = moved.Add };
            model.Open(hub: false, Rail, null, null, NoRows);

            Assert.True(model.Run(SettingsViewModel.PreviousCategory));
            Assert.Equal("updates", model.Selected);
            Assert.True(model.Run(SettingsViewModel.NextCategory));
            Assert.Equal("home", model.Selected);
            Assert.True(model.Run(SettingsViewModel.NextCategory));
            Assert.Equal("performance", model.Selected);
            Assert.Equal(new[] { Rail.Length - 1, 0, 1 }, moved);
        }

        [Fact]
        public void ACategoryIsPickedByItsId()
        {
            var moved = new List<int>();
            var model = new SettingsViewModel { Moved = moved.Add };
            model.Open(hub: true, Hub, null, null, NoRows);

            Assert.True(model.Run(SettingsViewModel.SelectCategory, "controller"));
            Assert.Equal("controller", model.Selected);
            Assert.Equal("settings.controller", model.FocusId);
            Assert.False(model.Run(SettingsViewModel.SelectCategory, "nowhere"));
            Assert.False(model.Run(SettingsViewModel.SelectCategory, 3));
            Assert.Equal("controller", model.Selected);
            Assert.Equal(new[] { Array.IndexOf(Hub, "controller") }, moved);
        }

        [Fact]
        public void TheViewSaysWhichCategoryItShows()
        {
            var model = new SettingsViewModel();
            model.Open(hub: false, Rail, null, null, NoRows);
            model.Show(Array.IndexOf(Rail, "accounts"));
            Assert.Equal("accounts", model.Selected);
            // A place outside the list changes nothing.
            model.Show(-1);
            model.Show(Rail.Length);
            Assert.Equal("accounts", model.Selected);
        }

        [Fact]
        public void WithNothingShownNothingMoves()
        {
            var moved = new List<int>();
            var model = new SettingsViewModel { Moved = moved.Add };
            Assert.Equal(0, model.Open(hub: false, Array.Empty<string>(), "home", null, NoRows));
            Assert.Null(model.Selected);
            Assert.False(model.Run(SettingsViewModel.NextCategory));
            Assert.False(model.Run(SettingsViewModel.PreviousCategory));
            Assert.Empty(moved);
        }
    }
}
