using Scarlett.Controls;
using Xunit;

namespace Scarlett.Tests
{
    public class SliderFitTests
    {
        [Theory]
        [InlineData(0, 140)]   // not measured yet
        [InlineData(700, 140)]
        [InlineData(540, 140)]
        [InlineData(500, 100)]
        [InlineData(460, 60)]
        [InlineData(459, 0)]   // too short to read: the arrows and the value stay
        [InlineData(387, 0)]   // Interface size 125 %: the row's name had no room at all
        public void TheBarGivesWayToTheRowsName(double list, double bar) => Assert.Equal(bar, SliderFit.Bar(list));

        [Fact]
        public void AValueWithoutABarTakesLessRoom() => Assert.True(SliderFit.Value(0) < SliderFit.Value(140));
    }
}
