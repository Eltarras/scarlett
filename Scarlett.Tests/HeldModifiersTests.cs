using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class HeldModifiersTests
    {
        private const int LeftCtrl = 0xA2, RightCtrl = 0xA3, LeftShift = 0xA0, RightShift = 0xA1, LeftAlt = 0xA4, Win = 0x5B, I = 0x49;

        [Fact]
        public void NothingIsHeldAtFirst()
        {
            var held = new HeldModifiers();
            Assert.False(held.Any);
            Assert.Equal(0, held.Flags);
            Assert.Null(held.Alone);
            Assert.Equal(I, held.With(I));
        }

        [Fact]
        public void AModifierIsHeldUntilItIsPressedAgain()
        {
            var held = new HeldModifiers();
            Assert.True(held.Toggle(LeftCtrl));
            Assert.True(held.Holds(LeftCtrl));
            Assert.True(held.Toggle(LeftCtrl));
            Assert.False(held.Holds(LeftCtrl));
            Assert.False(held.Any);
        }

        [Fact]
        public void EitherCapReleasesItsModifier()
        {
            var held = new HeldModifiers();
            held.Toggle(LeftCtrl);
            Assert.True(held.Holds(RightCtrl));
            held.Toggle(RightCtrl);
            Assert.False(held.Any);
        }

        [Fact]
        public void OtherKeysAreNotHeld()
        {
            var held = new HeldModifiers();
            Assert.False(held.Toggle(I));
            Assert.False(held.Holds(I));
            Assert.False(held.Any);
        }

        [Fact]
        public void AKeyCompletesTheCombinationWithEverythingHeld()
        {
            var held = new HeldModifiers();
            held.Toggle(LeftShift);
            held.Toggle(LeftCtrl);
            Assert.Equal(KeyCombo.Pack(I, ctrl: true, shift: true), held.With(I));
            held.Toggle(LeftAlt);
            held.Toggle(Win);
            Assert.Equal(KeyCombo.Pack(I, ctrl: true, shift: true, alt: true, win: true), held.With(I));
        }

        [Fact]
        public void OneHeldModifierAloneIsThatKeyLeftOrRight()
        {
            var held = new HeldModifiers();
            held.Toggle(RightShift);
            Assert.Equal(RightShift, held.Alone);
        }

        [Fact]
        public void HeldModifiersAloneEndOnTheOneHeldLast()
        {
            var held = new HeldModifiers();
            held.Toggle(LeftCtrl);
            held.Toggle(LeftAlt);
            Assert.Equal(KeyCombo.Pack(LeftAlt, ctrl: true), held.Alone);
            Assert.Equal(new ushort[] { LeftCtrl, LeftAlt }, KeyCombo.Keys(held.Alone!.Value));
        }

        [Fact]
        public void ReleasingTheLastOneFallsBackToTheOneBefore()
        {
            var held = new HeldModifiers();
            held.Toggle(LeftCtrl);
            held.Toggle(RightShift);
            held.Toggle(LeftShift);
            Assert.Equal(LeftCtrl, held.Alone);
        }

        [Fact]
        public void StartsFromACombinationWithItsModifiersHeld()
        {
            var held = new HeldModifiers(KeyCombo.Pack(I, ctrl: true, shift: true));
            Assert.Equal(KeyCombo.Ctrl | KeyCombo.Shift, held.Flags);
            Assert.Equal(KeyCombo.Pack(0x4B, ctrl: true, shift: true), held.With(0x4B));
        }

        [Fact]
        public void StartsFromAModifierKeyWithThatKeyHeld()
        {
            Assert.Equal(RightShift, new HeldModifiers(RightShift).Alone);
            int ctrlAlt = KeyCombo.Pack(LeftAlt, ctrl: true);
            Assert.Equal(ctrlAlt, new HeldModifiers(ctrlAlt).Alone);
        }

        [Fact]
        public void StartsEmptyFromASingleKeyOrNothing()
        {
            Assert.False(new HeldModifiers(I).Any);
            Assert.False(new HeldModifiers(0).Any);
            Assert.False(new HeldModifiers(null).Any);
        }
    }
}
