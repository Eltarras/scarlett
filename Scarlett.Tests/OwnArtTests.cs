using Scarlett.Services.Library;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A picture of the player's own as a game's art: what can be chosen, and how the pick is noted.</summary>
    public sealed class OwnArtTests
    {
        [Theory]
        [InlineData("cover.png", true)]
        [InlineData("COVER.JPG", true)]
        [InlineData("cover.jpeg", true)]
        [InlineData("cover.webp", true)]
        [InlineData("cover.gif", false)] // moving pictures aren't shown as art
        [InlineData("cover.mp4", false)]
        [InlineData("cover.png.exe", false)]
        [InlineData("png", false)]
        [InlineData("", false)]
        public void OnlyStillPicturesCanBeChosen(string file, bool accepted) => Assert.Equal(accepted, OwnArt.Accepts(file));

        [Fact]
        public void APickFindsItsCopyAgainAndEveryCopyHasANameOfItsOwn()
        {
            string name = OwnArt.NewName();
            Assert.Equal(name, OwnArt.NameOf(OwnArt.Pick(name)));
            Assert.NotEqual(name, OwnArt.NewName());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("https://cdn2.steamgriddb.com/grid/abc.png")]
        [InlineData("own:")]
        [InlineData("own:own_")]
        [InlineData("own:own_../../library.json")]
        [InlineData("own:..\\scarlett-settings.json")]
        public void AnythingElseIsNoCopy(string? pick) => Assert.Null(OwnArt.NameOf(pick));

        [Theory]
        [InlineData(FileAttributes.Archive, 100, true)]
        [InlineData(FileAttributes.Archive, 101, false)]
        [InlineData(FileAttributes.Offline, 1, false)]
        [InlineData((FileAttributes)0x400020, 1, false)] // OneDrive, online only
        public void APictureIsShownInTheListUnlessThatIsSlowOrDownloadsIt(FileAttributes attributes, int inFolder, bool shown) =>
            Assert.Equal(shown, OwnArt.Shows(attributes, inFolder));
    }
}
