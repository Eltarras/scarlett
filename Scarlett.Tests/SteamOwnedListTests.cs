using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class SteamOwnedListTests : IDisposable
    {
        private const string Account = "76561198000000000", Another = "76561198000000001";
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "scarlett-owned-" + Guid.NewGuid().ToString("N"));

        public SteamOwnedListTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, recursive: true);

        private static readonly List<(string AppId, string Name)> Games = new()
        {
            ("440", "Team Fortress 2"),
            ("1091500", "Cyberpunk 2077"),
            ("1245620", "ELDEN RING \"Deluxe\" – Édition"),
        };

        [Fact]
        public void TheListSteamGaveIsThereWhenSteamGivesNone()
        {
            Assert.True(SteamOwnedList.Save(_folder, Account, Games));
            Assert.Equal(Games, SteamOwnedList.Load(_folder, Account));
            Assert.NotNull(SteamOwnedList.KeptAt(_folder, Account));
        }

        [Fact]
        public void NothingIsKeptUntilSteamHasGivenAList()
        {
            Assert.Null(SteamOwnedList.Load(_folder, Account));
            Assert.Null(SteamOwnedList.KeptAt(_folder, Account));
        }

        [Fact]
        public void EachAccountHasItsOwnList()
        {
            SteamOwnedList.Save(_folder, Account, Games);
            Assert.Null(SteamOwnedList.Load(_folder, Another));
            SteamOwnedList.Save(_folder, Another, new List<(string, string)> { ("620", "Portal 2") });
            Assert.Equal(Games, SteamOwnedList.Load(_folder, Account));
            Assert.Equal(new List<(string, string)> { ("620", "Portal 2") }, SteamOwnedList.Load(_folder, Another));
        }

        [Fact]
        public void ANewerListReplacesTheOneKept()
        {
            SteamOwnedList.Save(_folder, Account, Games);
            var newer = new List<(string, string)>(Games) { ("620", "Portal 2") };
            SteamOwnedList.Save(_folder, Account, newer);
            Assert.Equal(newer, SteamOwnedList.Load(_folder, Account));
            Assert.Single(Directory.GetFiles(_folder)); // nothing left beside it
        }

        [Fact]
        public void AnEmptyAnswerDoesNotReplaceTheListKept()
        {
            SteamOwnedList.Save(_folder, Account, Games);
            Assert.False(SteamOwnedList.Save(_folder, Account, new List<(string, string)>()));
            Assert.Equal(Games, SteamOwnedList.Load(_folder, Account));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("""{"games":{}}""")]
        [InlineData("""{"games":[]}""")]
        [InlineData("""{"games":[{"id":440,"name":"Team Fortress 2"},{"id":"620"},{"name":"Portal"},"x"]}""")]
        public void AnUnreadableFileIsNoList(string content)
        {
            File.WriteAllText(SteamOwnedList.FileFor(_folder, Account)!, content);
            Assert.Null(SteamOwnedList.Load(_folder, Account));
        }

        [Fact]
        public void EntriesThatCannotBeReadAreLeftOut()
        {
            File.WriteAllText(SteamOwnedList.FileFor(_folder, Account)!,
                """{"games":[{"id":"440","name":"Team Fortress 2"},{"id":"620","name":""},{"id":"","name":"Nameless"},{"id":"70","name":"Half-Life","extra":1}]}""");
            Assert.Equal(new List<(string, string)> { ("440", "Team Fortress 2"), ("70", "Half-Life") }, SteamOwnedList.Load(_folder, Account));
        }

        [Theory]
        [InlineData("")]
        [InlineData("..\\..\\settings")]
        [InlineData("../settings")]
        [InlineData("7656119800000000a")]
        [InlineData("123456789012345678901")]
        public void OnlyASteamIdNamesAFile(string id)
        {
            Assert.Null(SteamOwnedList.FileFor(_folder, id));
            Assert.False(SteamOwnedList.Save(_folder, id, Games));
            Assert.Null(SteamOwnedList.Load(_folder, id));
            Assert.Empty(Directory.GetFiles(_folder));
        }

        [Fact]
        public void AFolderThatIsNotThereKeepsNothingAndDoesNotThrow()
        {
            string missing = Path.Combine(_folder, "missing");
            Assert.False(SteamOwnedList.Save(missing, Account, Games));
            Assert.Null(SteamOwnedList.Load(missing, Account));
        }
    }
}
