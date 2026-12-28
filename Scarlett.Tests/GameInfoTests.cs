using Scarlett.HostApi;
using Scarlett.Models;
using System;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class GameInfoTests
    {
        /// <summary>A game added by hand, with everything private filled in.</summary>
        private static Game Private() => new()
        {
            Key = "manual:3f2a9c1b7d4e",
            Source = GameSource.Manual,
            SourceId = "C:\\Users\\player\\Games\\Secret\\Game.exe",
            Name = "Secret Game",
            StoreName = "Store Secret Name",
            StoreId = "9NBLGGH4R315",
            InstallDir = "C:\\Users\\player\\Games\\Secret",
            LaunchKind = LaunchKind.Exe,
            LaunchTarget = "C:\\Users\\player\\Games\\Secret\\Launcher.exe",
            LaunchArgs = "-auth=token123 -user=player@example.com",
            WorkingDir = "D:\\Work",
            RunsAs = "SecretGame-Win64-Shipping.exe",
            Platform = "ps2",
            Emulator = "pcsx2",
            LastPlayed = 1_765_000_000,
            Added = 1_700_000_000,
            LocalCover = "C:\\Users\\player\\AppData\\cover.jpg",
            LocalLandscape = "C:\\Users\\player\\AppData\\landscape.jpg",
            LocalHero = "C:\\Users\\player\\AppData\\hero.jpg",
            LocalLogo = "C:\\Users\\player\\AppData\\logo.png",
        };

        [Fact]
        public void TheProjectionHasOnlyItsContractFields()
        {
            // Adding a field hands plugins more of the player's data: that has to be a deliberate change to this list.
            Assert.Equal(
                new[] { "Artwork", "Id", "Installed", "LastPlayed", "Played", "Playtime", "Source", "Title" },
                typeof(GameInfo).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal(
                new[] { "Cover", "Hero", "Landscape", "Logo" },
                typeof(GameArtwork).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void NothingPrivateGetsThrough()
        {
            var game = Private();
            var json = JsonSerializer.Serialize(GameInfo.From(game, secondsPlayed: 3600));
            foreach (var secret in new[]
            {
                game.Key, "3f2a9c1b7d4e", game.SourceId, game.StoreName!, game.StoreId!, game.InstallDir!, game.LaunchTarget,
                "token123", "player@example.com", game.WorkingDir!, game.RunsAs!, "pcsx2", "C:\\\\", "D:\\\\", "AppData",
            })
                Assert.DoesNotContain(secret, json, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ItKeepsWhatPluginsNeed()
        {
            var info = GameInfo.From(Private(), secondsPlayed: 5400);
            Assert.Equal("Secret Game", info.Title);
            Assert.Equal("manual", info.Source);
            Assert.True(info.Installed);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_765_000_000), info.LastPlayed);
            Assert.Equal(TimeSpan.FromMinutes(90), info.Playtime);
            Assert.True(info.Played);
            Assert.Equal(GameArtwork.None, info.Artwork); // a game added by hand has only local art
        }

        [Fact]
        public void TheIdIsOpaqueAndStable()
        {
            var id = GameInfo.IdFor("steam:504230");
            // Plugins keep notes under these IDs: a changed derivation would orphan all of them.
            Assert.Equal("g-8f24cec63fa8d128", id);
            Assert.Equal(id, GameInfo.IdFor("steam:504230"));
            Assert.Equal(id, GameInfo.From(new Game { Key = "steam:504230", Source = GameSource.Steam, SourceId = "504230" }).Id);
            Assert.DoesNotContain("504230", id);
            Assert.NotEqual(id, GameInfo.IdFor("steam:504231"));
            Assert.NotEqual(id, GameInfo.IdFor("epic:504230"));
        }

        [Fact]
        public void NeverPlayedHasNoDates()
        {
            var info = GameInfo.From(new Game { Key = "gog:1", Source = GameSource.Gog, SourceId = "1", Name = "New" });
            Assert.Null(info.LastPlayed);
            Assert.Null(info.Playtime);
            Assert.False(info.Played);
            Assert.True(GameInfo.From(new Game { Key = "gog:1", Source = GameSource.Gog }, secondsPlayed: 60).Played);
            Assert.False(GameInfo.From(new Game { Key = "gog:1", Source = GameSource.Gog }, secondsPlayed: 0).Played);
        }

        [Fact]
        public void EveryStoreHasAStableSourceName()
        {
            Assert.Equal(
                new[] { "steam", "xbox", "epic", "gog", "manual", "emulated", "ubisoft", "ea", "battlenet", "recomplauncher" },
                Enum.GetValues<GameSource>().Select(GameInfo.SourceName));
        }

        [Fact]
        public void SteamGamesGetTheirPublicArtwork()
        {
            var art = GameInfo.From(new Game { Key = "steam:504230", Source = GameSource.Steam, SourceId = "504230" }).Artwork;
            Assert.Equal("https://cdn.cloudflare.steamstatic.com/steam/apps/504230/library_600x900.jpg", art.Cover);
            Assert.Equal("https://cdn.cloudflare.steamstatic.com/steam/apps/504230/header.jpg", art.Landscape);
            Assert.Equal("https://cdn.cloudflare.steamstatic.com/steam/apps/504230/library_hero.jpg", art.Hero);
            Assert.Equal("https://cdn.cloudflare.steamstatic.com/steam/apps/504230/logo.png", art.Logo);
        }

        [Fact]
        public void OtherStoresGetNoArtworkUrls()
        {
            var xbox = new Game { Key = "xbox:Microsoft.Forza_8wekyb3d8bbwe", Source = GameSource.Xbox, SourceId = "Microsoft.Forza_8wekyb3d8bbwe", LocalCover = "C:\\cover.jpg" };
            Assert.Equal(GameArtwork.None, GameInfo.From(xbox).Artwork);
            // A Steam entry whose ID isn't an app number (never expected) gets no URL built from it.
            Assert.Equal(GameArtwork.None, GameInfo.From(new Game { Key = "steam:x", Source = GameSource.Steam, SourceId = "../x" }).Artwork);
        }

        [Fact]
        public void AGameNoLongerInTheLibraryIsStillDescribed()
        {
            var info = GameInfo.Unlisted("xbox:Gone_8wekyb3d8bbwe", "Gone Game");
            Assert.Equal(GameInfo.IdFor("xbox:Gone_8wekyb3d8bbwe"), info.Id);
            Assert.Equal("Gone Game", info.Title);
            Assert.Equal(GameInfo.UnknownSource, info.Source);
            Assert.False(info.Installed);
            Assert.DoesNotContain("Gone_8wekyb3d8bbwe", JsonSerializer.Serialize(info));
        }
    }
}
