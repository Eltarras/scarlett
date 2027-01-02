using Scarlett.Surfaces;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowSettingsRulesTests
    {
        private static SettingControl Of(bool full = false, bool fact = false, bool on = false, bool pick = false, bool bar = false, bool adjust = false, bool invoke = false) =>
            WindowSettingsRules.ControlOf(full, fact, on, pick, bar, adjust, invoke);

        [Fact]
        public void ARowsKindGivesItsControl()
        {
            Assert.Equal(SettingControl.Switch, Of(on: true, adjust: true));
            Assert.Equal(SettingControl.Choice, Of(pick: true, adjust: true));
            Assert.Equal(SettingControl.Slider, Of(bar: true, adjust: true));
            Assert.Equal(SettingControl.Steps, Of(adjust: true));
            Assert.Equal(SettingControl.Press, Of(invoke: true));
            Assert.Equal(SettingControl.None, Of());
        }

        [Fact]
        public void AFactIsNeverPressedAndAPageOfFullScreenIsOnlyOpenedThere()
        {
            Assert.Equal(SettingControl.None, Of(fact: true, bar: true, invoke: true));
            Assert.Equal(SettingControl.FullScreen, Of(full: true, pick: true, adjust: true));
            Assert.Equal(SettingControl.FullScreen, Of(full: true, invoke: true));
        }

        [Theory]
        [InlineData("sound", true)]
        [InlineData("SOUNDS menus", true)]   // one word in the label, one in the description
        [InlineData("system sound", true)]   // and one in the category's name
        [InlineData("sound battery", false)]
        [InlineData("   ", false)]
        public void SearchNeedsEveryWord(string search, bool found) =>
            Assert.Equal(found, WindowSettingsRules.Matches(search, "Navigation sounds", "Play sounds as you move through menus.", "System"));

        [Fact]
        public void SearchLooksPastAccentsAndAMissingDescription()
        {
            Assert.True(WindowSettingsRules.Matches("energia", "Energía", null, "Sistema"));
            Assert.False(WindowSettingsRules.Matches("juego", "Energía", null, "Sistema"));
        }

        [Theory]
        [InlineData(660, 245, false)] // the size it opens at
        [InlineData(390, 245, true)]  // the smallest
        [InlineData(300, 60, false)]  // a switch stays beside them
        [InlineData(double.PositiveInfinity, 245, false)]
        public void AWideControlGoesUnderWordsWithTooLittleRoom(double room, double control, bool under) =>
            Assert.Equal(under, WindowSettingsRules.Under(room, control));

        [Fact]
        public void TheWayToAPageEndsBeforeOneNoRowOpened()
        {
            Assert.Equal(new[] { "Language", "More" }, WindowSettingsRules.Way(["Language", "More"], out bool whole));
            Assert.True(whole);
            Assert.Equal(new[] { "Language" }, WindowSettingsRules.Way(["Language", null, "More"], out whole));
            Assert.False(whole);
            Assert.Empty(WindowSettingsRules.Way([], out whole));
            Assert.True(whole);
        }
    }
}
