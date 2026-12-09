using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class ControllerMenuShortcutTests
    {
        [Fact]
        public void FiresOncePerPress()
        {
            var shortcut = new ControllerMenuShortcut();
            Assert.False(shortcut.Poll(false));
            Assert.True(shortcut.Poll(true));
            Assert.False(shortcut.Poll(true));
            Assert.False(shortcut.Poll(true));
            Assert.False(shortcut.Poll(false));
            Assert.True(shortcut.Poll(true));
        }

        [Fact]
        public void IgnoresAPressAlreadyDownWhenEnabling()
        {
            var shortcut = new ControllerMenuShortcut();
            Assert.False(shortcut.Poll(true));
            Assert.False(shortcut.Poll(true));
            Assert.False(shortcut.Poll(false));
            Assert.True(shortcut.Poll(true));
            shortcut.Reset();
            Assert.False(shortcut.Poll(true));
        }

        [Fact]
        public void ATapFiresWhenTheButtonIsLetGo()
        {
            var tap = new ControllerTapShortcut();
            Assert.False(tap.Poll(false, 0));
            Assert.False(tap.Poll(true, 50));
            Assert.False(tap.Poll(true, 150));
            Assert.True(tap.Poll(false, 200));
            Assert.False(tap.Poll(false, 250));
        }

        [Fact]
        public void ALongPressIsLeftToWindows()
        {
            var tap = new ControllerTapShortcut();
            Assert.False(tap.Poll(false, 0));
            Assert.False(tap.Poll(true, 50));
            Assert.False(tap.Poll(true, 400));
            Assert.False(tap.Poll(false, 50 + ControllerTapShortcut.LongPressMs));
            Assert.False(tap.Poll(true, 2000));
            Assert.True(tap.Poll(false, 2100));
        }

        [Fact]
        public void ATapIgnoresAButtonAlreadyDownWhenEnabling()
        {
            var tap = new ControllerTapShortcut();
            Assert.False(tap.Poll(true, 0));
            Assert.False(tap.Poll(false, 100));
            Assert.False(tap.Poll(true, 200));
            tap.Reset();
            Assert.False(tap.Poll(false, 300));
        }

        private const int LongPress = ControllerTapShortcut.LongPressMs;

        [Fact]
        public void AShortPressIsATapWhenLetGo()
        {
            var gesture = new ControllerPressOrHold();
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 0));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 50));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 300));
            Assert.Equal(ButtonGesture.Tap, gesture.Poll(false, 350));
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 400));
        }

        [Fact]
        public void AHoldFiresOnceWhileStillDownAndTheReleaseIsNoTap()
        {
            var gesture = new ControllerPressOrHold();
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 0));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 100));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 100 + LongPress - 1));
            Assert.Equal(ButtonGesture.Hold, gesture.Poll(true, 100 + LongPress));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 2000));
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 2100));
            // The next press starts afresh.
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 2200));
            Assert.Equal(ButtonGesture.Tap, gesture.Poll(false, 2300));
        }

        [Fact]
        public void APressOrHoldIgnoresAButtonAlreadyDownWhenWatchingStarts()
        {
            var gesture = new ControllerPressOrHold();
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 0));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 2000));
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 2100));
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 2200));
            gesture.Reset();
            Assert.Equal(ButtonGesture.None, gesture.Poll(true, 2300 + LongPress));
            Assert.Equal(ButtonGesture.None, gesture.Poll(false, 2400 + LongPress));
        }
    }
}
