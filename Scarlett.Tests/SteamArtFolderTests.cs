using Scarlett.Services.Library;
using System;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SteamArtFolderTests : IDisposable
    {
        private const string Account = "76561198000000001", Other = "76561198000000002";
        private readonly string _folder = Directory.CreateTempSubdirectory("scarlett-art").FullName;

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private string[] Yours(string[] art, string[] listed, bool complete, string? account = Account) =>
            SteamArtFolder.Yours(_folder, account, art, listed, complete).ToArray();

        [Fact]
        public void WithSteamsListOnlyWhatItNamesIsYours() =>
            Assert.Empty(Yours(["10", "620"], ["10"], complete: true));

        [Fact]
        public void WithoutAListEveryGameWithArtIsShownAsNothingElseIsKnown()
        {
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false));
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false, account: null));
        }

        [Fact]
        public void WhatIsNotYoursStaysOutWhenSteamGivesNoListLater()
        {
            Yours(["10", "620"], ["10"], complete: true);
            // Offline, or the sign-in expired. 730 is new since: bought meanwhile, as far as anyone can tell.
            Assert.Equal(new[] { "730" }, Yours(["10", "620", "730"], ["10"], complete: false));
            // Another account on the PC may own what this one doesn't.
            Assert.Equal(new[] { "10", "620" }, Yours(["10", "620"], [], complete: false, account: Other));
        }

        [Fact]
        public void AGameBoughtSinceIsYoursAgain()
        {
            Yours(["620"], ["10"], complete: true);
            Yours(["620"], ["10", "620"], complete: true);
            Assert.Equal(new[] { "620" }, Yours(["620"], [], complete: false));
        }
    }
}
