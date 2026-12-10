using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class PadFaceTests
    {
        [Fact]
        public void ShouldersAreSpelledThePadSpellsThem()
        {
            Assert.Equal("L1", PadFace.RemapText("LB"));
            Assert.Equal("R1", PadFace.RemapText("RB"));
            Assert.Equal("L2", PadFace.RemapText("LT"));
            Assert.Equal("R2", PadFace.RemapText("RT"));
            Assert.Equal("L1 / R1", PadFace.RemapText("LB / RB"));
            Assert.Equal("L2 / R2", PadFace.RemapText("LT / RT"));
        }

        [Fact]
        public void EverythingElseIsLeftAlone()
        {
            // The face buttons are drawn, not spelled, and the marks both pads share (the D-pad's
            // arrows, the sticks) read the same on either.
            foreach (var key in new[] { "A", "B", "X", "Y", "≡", "", "↑↓←→", "LB / RT" })
                Assert.Equal(key, PadFace.RemapText(key));
        }

        [Fact]
        public void TheFlagOnlyMovesWhenThePadDoes()
        {
            int changes = 0;
            void Watch() => changes++;
            PadFace.Changed += Watch;
            try
            {
                PadFace.Set(false); // as it starts: no pad of either kind yet
                Assert.Equal(0, changes);
                PadFace.Set(true);
                Assert.True(PadFace.PlayStation);
                Assert.Equal(1, changes);
                PadFace.Set(true); // a second pad: still PlayStation, no second change
                Assert.Equal(1, changes);
                PadFace.Set(false);
                Assert.False(PadFace.PlayStation);
                Assert.Equal(2, changes);
            }
            finally
            {
                PadFace.Changed -= Watch;
            }
        }
    }
}
