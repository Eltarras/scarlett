using Scarlett.Models;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LaunchIdentityTests
    {
        [Fact]
        public void StoreAppAddedByHandIsKnownByItsPackageFamily()
        {
            var xboxApp = new Game
            {
                Source = GameSource.Manual, IsApp = true, LaunchKind = LaunchKind.Aumid,
                SourceId = "Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App",
                LaunchTarget = "Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App",
            };
            Assert.Equal("Microsoft.GamingApp_8wekyb3d8bbwe", LaunchIdentity.PackageFamily(xboxApp));
            Assert.Null(LaunchIdentity.InstallDir(xboxApp));
        }

        [Fact]
        public void XboxGameKeepsItsStoreFamily()
        {
            var game = new Game { Source = GameSource.Xbox, SourceId = "Fam_abc", LaunchKind = LaunchKind.Aumid, LaunchTarget = "Fam_abc!Game" };
            Assert.Equal("Fam_abc", LaunchIdentity.PackageFamily(game));
        }

        [Fact]
        public void ProgramsHaveNoPackageFamily()
        {
            var exe = new Game { Source = GameSource.Manual, LaunchKind = LaunchKind.Exe, LaunchTarget = @"C:\Tools\app.exe" };
            var uri = new Game { Source = GameSource.Manual, LaunchKind = LaunchKind.Uri, LaunchTarget = "steam://rungameid/1" };
            Assert.Null(LaunchIdentity.PackageFamily(exe));
            Assert.Null(LaunchIdentity.PackageFamily(uri));
        }

        [Fact]
        public void ShortcutIsFollowedToTheProgramsFolder()
        {
            var app = new Game
            {
                Source = GameSource.Manual, IsApp = true, LaunchKind = LaunchKind.Exe,
                LaunchTarget = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Discord.lnk",
            };
            Assert.Equal(@"C:\Apps\Discord\", LaunchIdentity.InstallDir(app, _ => @"C:\Apps\Discord\Discord.exe"));
            // An unreadable shortcut gives no folder rather than the Start menu's.
            Assert.Null(LaunchIdentity.InstallDir(app, _ => null));
        }

        [Fact]
        public void DriveRootsAreTooBroad()
        {
            var game = new Game { Source = GameSource.Manual, LaunchKind = LaunchKind.Exe, LaunchTarget = @"D:\game.exe" };
            Assert.Null(LaunchIdentity.InstallDir(game));
            game.InstallDir = @"D:\Games\Thing";
            Assert.Equal(@"D:\Games\Thing\", LaunchIdentity.InstallDir(game));
        }
    }
}
