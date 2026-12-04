using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class ExperimentalHandheldTests
    {
        [Theory]
        [InlineData("  lenovo ", "LENOVO", "83E1", "LNVNB161216", "legion-go")]
        [InlineData("LENOVO", "LENOVO", "83N1", "", "legion-go-2")]
        [InlineData("LENOVO", "LENOVO", "83L3", "LNVNB161216", "legion-go-s")]
        [InlineData("LENOVO", "LENOVO", "83Q3", "", "legion-go-s")]
        [InlineData("", "Micro-Star International Co., Ltd.", "", " ms-1t41 ", "msi-claw-a1m")]
        [InlineData("MSI", "", "", "MS-1T42", "msi-claw-7-ai-plus")]
        [InlineData("MSI", "", "", "MS-1T52", "msi-claw-8-ai-plus")]
        [InlineData("Micro-Star International Co., Ltd.", "Micro-Star International Co., Ltd.", "Claw 8 AI+ A2VM", "MS-1T52", "msi-claw-8-ai-plus")]
        [InlineData("MSI", "", "", "MS-1T8K", "msi-claw-a8")]
        [InlineData("MSI", "", "", "MS-1T91", "msi-claw-8-ex-ai-plus")]
        [InlineData("", "ONE-NETBOOK TECHNOLOGY CO., LTD.", "", "ONEXPLAYER X1z", "onexplayer-x1-amd")]
        [InlineData("ONE-NETBOOK", "ONE-NETBOOK", "ONEXPLAYER X1 i", "Default string", "onexplayer-x1-intel")]
        [InlineData("ONE-NETBOOK", "ONE-NETBOOK", "ONEXPLAYER X1 mini", "ONEXPLAYER X1 mini", "onexplayer-x1-mini")]
        [InlineData("ONE-NETBOOK", "", "onexplayer x1pro eva-02", "", "onexplayer-x1-pro")]
        [InlineData("ONE-NETBOOK", "", "ONEXPLAYER 2 PRO ARP23P EVA-01", "", "onexplayer-2-pro")]
        public void RecognizesSupportedHardware(string maker, string boardMaker, string product, string board, string id)
        {
            Assert.Equal(id, ExperimentalHandheld.Match(maker, boardMaker, product, board)?.Id);
        }

        [Theory]
        [InlineData("", "", "", "")]
        [InlineData("ASUSTeK COMPUTER INC.", "", "ROG Xbox Ally X RC73X", "RC73X")]
        [InlineData("Other manufacturer", "", "83E1", "MS-1T52")]
        [InlineData("LENOVO", "LENOVO", "83E10", "")]
        [InlineData("MSI", "MSI", "Claw", "MS-1T99")]
        [InlineData("ONE-NETBOOK", "", "ONEXPLAYER unknown model", "")]
        public void LeavesUnknownHardwareOnTheGenericPath(string maker, string boardMaker, string product, string board)
        {
            Assert.Null(ExperimentalHandheld.Match(maker, boardMaker, product, board));
        }
    }
}
