using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Which installed Store apps are games, from Microsoft's catalogue answers, cut down to the fields around those read.</summary>
    public sealed class StoreAppKindsTests
    {
        private const string Ori = "Microsoft.OriandtheBlindForestDefinitiveEdition_8wekyb3d8bbwe";
        private const string ResidentEvil7 = "F024294D.RESIDENTEVIL7biohazard_8fty0by30jkny";
        private const string Netflix = "4DF9E0F8.Netflix_mcm4njqhnhss8";
        private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        private static string Product(string id, string kind, string family, string? category) => $$"""
            {
              "LastModifiedDate": "2026-11-02T09:11:27.0000000Z",
              "LocalizedProperties": [ { "ProductTitle": "A title", "Images": [ { "ImagePurpose": "Poster" } ] } ],
              "ProductId": "{{id}}",
              "Properties": {
                "PackageFamilyName": "{{family}}",
                "Category": {{(category == null ? "null" : $"\"{category}\"")}},
                "XboxConsoleGenCompatible": null
              },
              "AlternateIds": [ { "IdType": "XboxTitleId", "Value": "1234567890" } ],
              "ProductType": "{{kind}}",
              "ProductKind": "{{kind}}"
            }
            """;

        private static StoreAppAnswer Read(string family, params string[] products)
        {
            using var doc = JsonDocument.Parse($$"""{ "BigIds": [ "X" ], "HasMorePages": false, "Products": [ {{string.Join(",", products)}} ], "TotalResultCount": {{products.Length}} }""");
            return StoreAppKinds.Read(doc.RootElement, family, Now);
        }

        // ── What the catalogue says ─────────────────────────────────────────

        [Theory]
        [InlineData(Ori, "9NBLGGH1Z6FB", "Platformer")]
        [InlineData(ResidentEvil7, "9NBLGGH4SPK6", "Action & adventure")]
        public void AnOlderGameIsAGameAndSaysItsStoreId(string family, string id, string category)
        {
            var answer = Read(family, Product(id, "Game", family, category));

            Assert.True(answer.Game);
            Assert.Equal(id, answer.ProductId);
        }

        [Theory]
        [InlineData(Netflix, "9WZDNCRFJ3TJ", "Entertainment")]
        [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "9NCBCSZSJRSB", "Music")]
        [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe", "9WZDNCRFHVN5", "Utilities & tools")]
        [InlineData("26996E025D6E7.XboxControllerTester_9h6symcvjjpca", "9N0C5DM13TRF", "Utilities & tools")]
        public void AnOrdinaryAppIsNot(string family, string id, string category)
        {
            var answer = Read(family, Product(id, "Application", family, category));

            Assert.False(answer.Game);
            Assert.Equal(id, answer.ProductId); // known, so it isn't asked about again
        }

        [Theory]
        [InlineData("Tools")]
        [InlineData("Companion")]
        [InlineData("Video")]
        public void WhatTheGamesSectionCallsAToolIsNotAGame(string category) =>
            Assert.False(Read(Ori, Product("9NBLGGH1Z6FB", "Game", Ori, category)).Game);

        [Fact]
        public void AGameWithoutACategoryIsStillAGame() => Assert.True(Read(Ori, Product("9NBLGGH1Z6FB", "Game", Ori, null)).Game);

        [Fact]
        public void AnAddOnIsNotAGame() => Assert.False(Read(Ori, Product("9NBLGGH1Z6FC", "Durable", Ori, "Platformer")).Game);

        [Fact]
        public void TheGameCountsWhenThePackageIsSoldAsMoreThanOneProduct()
        {
            var answer = Read(Ori, Product("9AAAAAAAAAAA", "Application", Ori, "Other"), Product("9NBLGGH1Z6FB", "Game", Ori, "Platformer"));

            Assert.True(answer.Game);
            Assert.Equal("9NBLGGH1Z6FB", answer.ProductId);
        }

        [Fact]
        public void AnotherPackagesProductSaysNothing()
        {
            var answer = Read(Netflix, Product("9NBLGGH1Z6FB", "Game", Ori, "Platformer"));

            Assert.False(answer.Game);
            Assert.Null(answer.ProductId);
        }

        [Fact]
        public void ThePackageNameIsReadInAnyCase() => Assert.True(Read(Ori.ToLowerInvariant(), Product("9NBLGGH1Z6FB", "Game", Ori, "Platformer")).Game);

        [Fact]
        public void AnAnswerWithoutProductsMeansUnknownAndIsAskedAgainInAWeek()
        {
            var answer = Read(Ori);

            Assert.False(answer.Game);
            Assert.Null(answer.ProductId);
            Assert.False(answer.Stale(Now.AddDays(6)));
            Assert.True(answer.Stale(Now.AddDays(8)));
        }

        [Fact]
        public void AKnownProductIsNeverAskedAboutAgain() =>
            Assert.False(Read(Netflix, Product("9WZDNCRFJ3TJ", "Application", Netflix, "Entertainment")).Stale(Now.AddYears(3)));

        [Fact]
        public void SomethingElseThanAnAnswerIsRefused()
        {
            using var doc = JsonDocument.Parse("""{ "code": "BadRequest" }""");
            Assert.ThrowsAny<Exception>(() => StoreAppKinds.Read(doc.RootElement, Ori, Now));
        }

        [Fact]
        public void OnlyThePackageAndTheCountryAreSent() =>
            Assert.Equal("https://displaycatalog.mp.microsoft.com/v7.0/products/lookup?alternateId=PackageFamilyName"
                + $"&value={Ori}&market=NO&languages=en-us&fieldsTemplate=Details", StoreAppKinds.Url(Ori, "NO"));

        // ── Which packages are asked about ──────────────────────────────────

        [Fact]
        public void OnlyWholeAppsFromTheStoreAreAskedAbout()
        {
            Assert.True(StoreAppKinds.MayBeGame(Ori, fromStore: true, partOfAnother: false));
            Assert.False(StoreAppKinds.MayBeGame(Ori, fromStore: false, partOfAnother: false));
            Assert.False(StoreAppKinds.MayBeGame(Ori, fromStore: true, partOfAnother: true));
        }

        [Fact]
        public void SolitaireComesWithWindowsAndStaysOut() =>
            Assert.False(StoreAppKinds.MayBeGame("Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe", fromStore: true, partOfAnother: false));

        // ── Added by hand before ────────────────────────────────────────────

        private static Game Found(string family, bool older = true) => new()
        {
            Key = "xbox:" + family, Source = GameSource.Xbox, SourceId = family, Name = "A Game",
            LaunchKind = LaunchKind.Aumid, LaunchTarget = family + "!App", OlderStoreGame = older,
        };

        private static Game ByHand(string target, LaunchKind kind = LaunchKind.Aumid, bool app = false) => new()
        {
            Key = "manual:1", Source = GameSource.Manual, SourceId = "1", Name = "Mine", LaunchKind = kind, LaunchTarget = target, IsApp = app,
        };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGameAddedByHandIsNotListedTwice(bool asApp)
        {
            var ori = Found(Ori);
            var found = new[] { ori, Found(ResidentEvil7) };

            Assert.Same(ori, Assert.Single(StoreAppKinds.AddedByHand(found, new[] { ByHand(Ori.ToLowerInvariant() + "!App", app: asApp) })));
        }

        [Fact]
        public void TheFoundOneIsListedWithoutAnEntryOfItsOwn()
        {
            var found = new[] { Found(Ori) };

            Assert.Empty(StoreAppKinds.AddedByHand(found, Enumerable.Empty<Game>()));
            Assert.Empty(StoreAppKinds.AddedByHand(found, new[] { ByHand(Netflix + "!Netflix.App"), ByHand(@"C:\Games\Ori\ori.exe", LaunchKind.Exe) }));
        }

        [Fact]
        public void TodaysXboxGamesAreLeftAsTheyWere() =>
            Assert.Empty(StoreAppKinds.AddedByHand(new[] { Found(Ori, older: false) }, new[] { ByHand(Ori + "!App") }));
    }
}
