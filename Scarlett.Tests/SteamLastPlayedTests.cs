using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When Steam says each game was last played on any device: kept for when it can't be asked.</summary>
    public sealed class SteamLastPlayedTests : IDisposable
    {
        private const string Account = "76561198000000000", Other = "76561198000000001";
        private const long Monday = 1_790_000_000, Tuesday = Monday + 86_400;
        private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Tuesday + 3600);

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "scarlett-played-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            SafeFile.Flush();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        private IReadOnlyDictionary<string, long> Settle(Dictionary<string, long>? given, string account = Account) =>
            SteamLastPlayed.Settle(_folder, account, given, Now);

        [Fact]
        public void OfflineOrSignedOutTheLastTimesAreUsed()
        {
            Settle(new() { ["440"] = Monday });
            Assert.Equal(Monday, Settle(null)["440"]);
            Assert.Equal(Monday, Settle(new())["440"]);
            Assert.Empty(Settle(null, Other));
        }

        [Fact]
        public void ALaterTimeCountsAndAnEarlierOneDoesNot()
        {
            Settle(new() { ["440"] = Monday, ["620"] = Tuesday });
            var times = Settle(new() { ["440"] = Tuesday, ["620"] = Monday });
            Assert.Equal(Tuesday, times["440"]);
            Assert.Equal(Tuesday, times["620"]);
        }

        [Fact]
        public void TimesThatSayNothingAreLeftOut() =>
            Assert.Empty(Settle(new() { ["1"] = 0, ["2"] = 86_400 /* what Steam gives for long ago */, ["3"] = Now.ToUnixTimeSeconds() + 200_000 }));

        [Theory]
        [InlineData("")]
        [InlineData("[1]")]
        public void ABrokenFileIsNoTimes(string content)
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, $"steam-played-{Account}.json"), content);
            Assert.Empty(Settle(null));
            Assert.Equal(Monday, Settle(new() { ["440"] = Monday })["440"]);
        }
    }
}
