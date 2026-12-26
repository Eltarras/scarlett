using System.IO;
using System.Linq;
using Scarlett.Services.SaveBackups;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Finding a game in Ludusavi's list: only a name without doubt is taken, the rest is the player's to say.</summary>
    public sealed class SaveTitlesTests
    {
        private const string List = """
            ---
            Celeste:
              files:
                "<base>/Saves":
                  tags:
                    - save
              steam:
                id: 504230
            Doom:
              files: {}
            Doom (2016):
              files: {}
            "Nier: Automata":
              files: {}
            "\"LIFE\" not found":
              files: {}
            'Tom''s Game':
              files: {}
            Automata GOTY:
              alias: "Nier: Automata"
            Pokémon Café:
              files: {}
            "The Witcher 3: Wild Hunt":
              files: {}
            Empty Entry: {}
            Stardew Valley:
              files: {}
            """;

        private static SaveTitle[] Titles() => SaveTitles.Read(new StringReader(List)).ToArray();

        private static SaveMatch Find(string name) => SaveTitles.Find(Titles(), name);

        [Fact]
        public void ReadsTheNamesAndNothingUnderThem()
        {
            Assert.Equal(new[] { "Celeste", "Doom", "Doom (2016)", "Nier: Automata", "\"LIFE\" not found", "Tom's Game", "Automata GOTY",
                "Pokémon Café", "The Witcher 3: Wild Hunt", "Empty Entry", "Stardew Valley" }, Titles().Select(t => t.Title));
            Assert.Equal("Nier: Automata", Titles().Single(t => t.AliasOf != null).Primary);
        }

        [Theory]
        [InlineData("\"a\\\\b \\\"c\\\"\"", "a\\b \"c\"")]
        [InlineData("\"\\u00e9\\x41\\U0001F600\"", "éA😀")]
        [InlineData("'it''s'", "it's")]
        [InlineData("plain [x]", "plain [x]")]
        [InlineData("\"\\u00\"", null)]
        [InlineData("\"\\q\"", null)]
        [InlineData("\"open", null)]
        public void ReadsAName(string yaml, string? name) => Assert.Equal(name, SaveTitles.Unquoted(yaml));

        [Theory]
        [InlineData("Celeste", "Celeste")]
        [InlineData("  CELESTE ", "Celeste")]
        [InlineData("NieR Automata™", "Nier: Automata")]
        [InlineData("Pokemon Cafe", "Pokémon Café")]
        [InlineData("Toms Game", "Tom's Game")]
        [InlineData("Automata GOTY", "Nier: Automata")] // another name of it: backed up under its own
        [InlineData("Celeste (2018)", "Celeste")]
        public void TheSameNameIsSure(string name, string title) => Assert.Equal(title, Find(name).Sure);

        [Theory]
        [InlineData("Doom", "Doom")]                       // two games are called this
        [InlineData("Doom (2016)", "Doom (2016)")]         // also with the year, which may be the player's own
        [InlineData("Witcher 3", "The Witcher 3: Wild Hunt")]
        [InlineData("Celeste v1.4", "Celeste")]
        [InlineData("StardewValley", "Stardew Valley")]
        public void ALikelyNameIsAsked(string name, string offered)
        {
            var match = Find(name);
            Assert.Null(match.Sure);
            Assert.Contains(offered, match.Likely);
        }

        [Theory]
        [InlineData("Zzqx Nothing Here")]
        [InlineData("???")]
        [InlineData("")]
        public void NothingLikeItIsNoMatch(string name)
        {
            Assert.Null(Find(name).Sure);
            Assert.DoesNotContain("Celeste", Find(name).Likely);
        }

        [Fact]
        public void OneWordInCommonIsNotEnoughWhenBothHaveOthers()
        {
            SaveTitle[] list = [new("Cat Quest"), new("Quest"), new("The Witcher 3: Wild Hunt")];
            Assert.Equal(new[] { "Quest" }, SaveTitles.Find(list, "Zzqx Pretend Quest").Likely);
            Assert.Equal(new[] { "The Witcher 3: Wild Hunt" }, SaveTitles.Find(list, "Witcher 3 GOTY Edition").Likely);
        }

        [Fact]
        public void OffersTheBestFirstAndNotTooMany()
        {
            var many = Enumerable.Range(1, 50).Select(i => new SaveTitle($"Star Game {i}")).Append(new SaveTitle("Star Game"));
            var match = SaveTitles.Find(many, "star game");
            Assert.Equal(SaveTitles.Offered, match.Likely.Count);
            Assert.Equal("Star Game", match.Likely[0]);
        }
    }
}
