using Scarlett.Surfaces;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class ShellTabsTests
    {
        private static bool All(string id) => true;

        [Fact]
        public void TheTabsAreInTheHeadersOrderUnderTheirScreensIds()
        {
            // The screens' IDs (ISurface.Id) and the Game Bar's "home" / "library" go by these: they never change.
            Assert.Equal(new[] { "home", "library", "game-pass", "store", "friends" }, ShellTabs.Order);
            Assert.Equal(new[] { "home", "library", "game-pass", "store", "friends" },
                new[] { ShellTabs.Home, ShellTabs.Library, ShellTabs.GamePass, ShellTabs.Store, ShellTabs.Friends });
        }

        [Fact]
        public void EachHideSettingHidesItsOwnTab()
        {
            Assert.False(ShellTabs.IsVisible("game-pass", hideGamePass: true, hideStore: false, hideFriends: false));
            Assert.True(ShellTabs.IsVisible("store", hideGamePass: true, hideStore: false, hideFriends: false));
            Assert.False(ShellTabs.IsVisible("store", hideGamePass: false, hideStore: true, hideFriends: false));
            Assert.False(ShellTabs.IsVisible("friends", hideGamePass: false, hideStore: false, hideFriends: true));
            Assert.True(ShellTabs.IsVisible("friends", hideGamePass: true, hideStore: true, hideFriends: false));
        }

        [Fact]
        public void HomeAndTheLibraryAlwaysShow()
        {
            Assert.True(ShellTabs.IsVisible("home", true, true, true));
            Assert.True(ShellTabs.IsVisible("library", true, true, true));
        }

        [Fact]
        public void RbAndLbStepAlongTheHeader()
        {
            Assert.Equal("library", ShellTabs.Step("home", +1, All));
            Assert.Equal("game-pass", ShellTabs.Step("library", +1, All));
            Assert.Equal("store", ShellTabs.Step("game-pass", +1, All));
            Assert.Equal("friends", ShellTabs.Step("store", +1, All));
            Assert.Equal("store", ShellTabs.Step("friends", -1, All));
            Assert.Equal("home", ShellTabs.Step("library", -1, All));
        }

        [Fact]
        public void TheEndsWrapRound()
        {
            Assert.Equal("home", ShellTabs.Step("friends", +1, All));
            Assert.Equal("friends", ShellTabs.Step("home", -1, All));
        }

        [Fact]
        public void HiddenTabsArePassedOver()
        {
            var hidden = new HashSet<string> { "game-pass", "friends" };
            bool Shown(string id) => !hidden.Contains(id);
            Assert.Equal("store", ShellTabs.Step("library", +1, Shown));
            Assert.Equal("home", ShellTabs.Step("store", +1, Shown));
            Assert.Equal("store", ShellTabs.Step("home", -1, Shown));
            Assert.Equal("library", ShellTabs.Step("store", -1, Shown));
        }

        [Fact]
        public void WithOnlyHomeAndTheLibraryTheyTakeTurns()
        {
            bool Shown(string id) => id is "home" or "library";
            Assert.Equal("library", ShellTabs.Step("home", +1, Shown));
            Assert.Equal("home", ShellTabs.Step("library", +1, Shown));
            Assert.Equal("library", ShellTabs.Step("home", -1, Shown));
        }
    }
}
