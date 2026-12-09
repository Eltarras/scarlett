using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Which handheld family the detected models make (Handheld.FamilyFor), the one place the device's identity comes from.</summary>
    public sealed class HandheldTests
    {
        private const string Asustek = "ASUSTeK COMPUTER INC.";

        private static LegionModel Legion(string id) => LegionModel.Models.Single(model => model.Id == id);

        [Fact]
        public void NothingDetectedIsGeneric() =>
            Assert.Equal(HandheldFamily.Generic, Handheld.FamilyFor(null, null));

        [Theory]
        [InlineData("legion-go", "LegionGo")]
        [InlineData("legion-go-2", "LegionGo")]   // the same detachable controllers
        [InlineData("legion-go-s", "LegionGoS")]  // built-in controls
        public void EachLegionGoHasItsFamily(string id, string expected) =>
            Assert.Equal(expected, Handheld.FamilyFor(null, Legion(id)).ToString());

        [Fact]
        public void EveryKnownAllyIsAnAlly()
        {
            foreach (var model in AllyModel.Models)
                Assert.Equal(HandheldFamily.Ally, Handheld.FamilyFor(model, null));
        }

        [Fact]
        public void ANewerAllyIsAnAllyToo()
        {
            var newer = AllyModel.MatchUnrecognized(Asustek, Asustek, "ROG Ally Z RC75XA_RC75XA", "RC75XA");
            Assert.Equal(HandheldFamily.Ally, Handheld.FamilyFor(newer, null));
        }

        [Fact]
        public void AnAllyWinsOverALegionGo() =>
            Assert.Equal(HandheldFamily.Ally, Handheld.FamilyFor(AllyModel.Models[0], Legion("legion-go-s")));
    }
}
