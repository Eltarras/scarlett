using Scarlett.Controls;
using Xunit;

namespace Scarlett.Tests
{
    public class SettingsRowFitTests
    {
        [Fact]
        public void TheWordsGetWhatTheIconAndTheControlLeave()
        {
            Assert.Equal(360, SettingsRowFit.Beside(row: 498, lead: 20, control: 90, gap: 14));
            Assert.Equal(0, SettingsRowFit.Beside(row: 355, lead: 20, control: 406, gap: 14));
        }

        [Theory]
        [InlineData(360, 110, 0, 0, 900, false)]     // a switch: beside, as always
        [InlineData(132, 110, 0, 0, 900, false)]     // room for a few words a line
        [InlineData(44, 110, 55, 0, 760, true)]      // "Set the lights": one word a line
        [InlineData(108, 50, 0, 0, 90, false)]       // "Quiet" beside its slider, with a short note
        [InlineData(108, 50, 0, 0, 760, true)]       // the same with a long description
        [InlineData(108, 135, 135, 0, 0, true)]      // one long word, cut off
        [InlineData(126, 200, 90, 0, 0, false)]      // a name on two lines
        [InlineData(126, 322, 120, 0, 0, true)]      // a name cut off after three
        [InlineData(233, 588, 99, 0, 0, false)]      // a long game name on three lines: as it was
        [InlineData(222, 660, 99, 0, 0, true)]       // one cut off after three
        [InlineData(132, 60, 0, 193, 0, true)]       // chips cut off
        [InlineData(195, 60, 0, 193, 0, false)]
        public void AControlThatSqueezesTheWordsGoesUnderThem(double beside, double name, double word, double chips, double description, bool under) =>
            Assert.Equal(under, SettingsRowFit.Under(beside, new(name, word, chips, description)));

        [Theory]
        [InlineData(140, 260, 498, 140, 260)]   // both fit: as wide as their words
        [InlineData(140, 260, 355, 140, 215)]   // the longer one wraps
        [InlineData(260, 140, 355, 215, 140)]
        [InlineData(260, 240, 300, 150, 150)]   // both wrap
        public void ChoicesThatDoNotFitWrap(double first, double second, double room, double a, double b) =>
            Assert.Equal((a, b), SettingsRowFit.Choices(first, second, room));
    }
}
