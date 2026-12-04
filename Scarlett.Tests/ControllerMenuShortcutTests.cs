using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class ControllerMenuShortcutTests
    {
        [Fact]
        public void FiresOnceUntilTheChordIsReleased()
        {
            var shortcut = new ControllerMenuShortcut();
            Assert.False(shortcut.Poll(false, 0));
            Assert.False(shortcut.Poll(true, 100));
            Assert.False(shortcut.Poll(true, 599));
            Assert.True(shortcut.Poll(true, 600));
            Assert.False(shortcut.Poll(true, 1200));
            Assert.False(shortcut.Poll(false, 1300));
            Assert.False(shortcut.Poll(true, 1400));
            Assert.True(shortcut.Poll(true, 1900));
        }

        [Fact]
        public void IgnoresAChordAlreadyHeldWhenEnabling()
        {
            var shortcut = new ControllerMenuShortcut();
            Assert.False(shortcut.Poll(true, 10));
            Assert.False(shortcut.Poll(true, 810));
            Assert.False(shortcut.Poll(false, 900));
            Assert.False(shortcut.Poll(true, 1000));
            shortcut.Reset();
            Assert.False(shortcut.Poll(true, 1800));
        }
    }
}
