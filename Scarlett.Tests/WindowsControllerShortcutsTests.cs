using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowsControllerShortcutsTests
    {
        private const int NotSet = WindowsControllerShortcuts.NotSet;

        [Theory]
        [InlineData(1)]
        [InlineData(NotSet)]
        public void TakesTheShortcutAndPutsItBack(int before)
        {
            int? restore = null;
            Assert.Equal(0, WindowsControllerShortcuts.Next(true, before, ref restore));
            Assert.Equal(before, restore);
            // Already off: nothing more to write while Scarlett keeps it.
            Assert.Null(WindowsControllerShortcuts.Next(true, 0, ref restore));
            Assert.Equal(before, restore);
            Assert.Equal(before, WindowsControllerShortcuts.Next(false, 0, ref restore));
            Assert.Null(restore);
            Assert.Null(WindowsControllerShortcuts.Next(false, before, ref restore));
        }

        [Fact]
        public void LeavesAShortcutTheUserTurnedOffAlone()
        {
            int? restore = null;
            Assert.Null(WindowsControllerShortcuts.Next(true, 0, ref restore));
            Assert.Null(restore);
            Assert.Null(WindowsControllerShortcuts.Next(false, 0, ref restore));
        }

        [Fact]
        public void KeepsAShortcutTheUserTurnedBackOn()
        {
            int? restore = NotSet;
            Assert.Null(WindowsControllerShortcuts.Next(false, 1, ref restore));
            Assert.Null(restore);
        }

        [Fact]
        public void TakesTheShortcutAgainAfterWindowsSettingsGaveItBack()
        {
            int? restore = NotSet;
            Assert.Equal(0, WindowsControllerShortcuts.Next(true, 1, ref restore));
            Assert.Equal(NotSet, restore);
        }
    }
}
