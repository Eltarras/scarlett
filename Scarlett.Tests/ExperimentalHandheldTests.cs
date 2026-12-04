using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class ExperimentalHandheldTests
    {
        [Theory]
        [InlineData("  lenovo ", "LENOVO", "83E1", "legion-go")]
        [InlineData("LENOVO", "LENOVO", "83N1", "legion-go-2")]
        [InlineData("LENOVO", "LENOVO", "83L3", "legion-go-s")]
        [InlineData("LENOVO", "LENOVO", "83Q3", "legion-go-s")]
        public void RecognizesSupportedHardware(string maker, string boardMaker, string product, string id)
        {
            Assert.Equal(id, ExperimentalHandheld.Match(maker, boardMaker, product)?.Id);
        }

        [Theory]
        [InlineData("", "", "")]
        [InlineData("ASUSTeK COMPUTER INC.", "", "ROG Xbox Ally X RC73X")]
        [InlineData("Other manufacturer", "", "83E1")]
        [InlineData("LENOVO", "LENOVO", "83E10")]
        [InlineData("Micro-Star International Co., Ltd.", "Micro-Star International Co., Ltd.", "Claw 8 AI+ A2VM")]
        [InlineData("ONE-NETBOOK", "ONE-NETBOOK", "ONEXPLAYER X1 mini")]
        public void LeavesUnknownHardwareOnTheGenericPath(string maker, string boardMaker, string product)
        {
            Assert.Null(ExperimentalHandheld.Match(maker, boardMaker, product));
        }
    }
}
