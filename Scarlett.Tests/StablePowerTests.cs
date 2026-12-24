using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Boosting is on the Experimental channel only. On Stable the limits written are the ones 0.2.8 wrote: written down here,
    /// not worked out, so a change anywhere on the way to the firmware shows.
    /// </summary>
    public sealed class StablePowerTests
    {
        private static readonly PowerSource[] Sources = { PowerSource.Battery, PowerSource.Plugged };

        /// <summary>Each Ally as 0.2.8 had it: its board, and its lowest and highest limit.</summary>
        private static readonly (string Board, int Lowest, int Highest)[] Allys =
        {
            ("RC71LA", 7, 30), ("RC72LA", 7, 35), ("RC73YA", 7, 20), ("RC73XA", 5, 35), ("RC74XA", 5, 35),
        };

        public static IEnumerable<object[]> EveryAlly() => Allys.Select(a => new object[] { a.Board, a.Lowest, a.Highest });

        private static AllyModel Ally(string board) => AllyModel.Match("ASUSTeK COMPUTER INC.", "", "", board)!;

        /// <summary>What reaches an Ally's firmware for a limit, by the steps PowerService and AllyPower take.</summary>
        private static BoostLimits Written(AllyModel ally, int watts, PowerSource source, UpdateChannel channel) =>
            ally.PowerLimits(PowerBoost.For(watts, ally.MakersLimits(source, channel)));

        [Fact]
        public void OnlyTheExperimentalChannelBoosts()
        {
            Assert.False(PowerBoost.Offered(UpdateChannel.Stable));
            Assert.True(PowerBoost.Offered(UpdateChannel.Experimental));
        }

        [Theory]
        [MemberData(nameof(EveryAlly))]
        public void OnStableEveryAllyWritesThreeEqualLimitsAsBefore(string board, int lowest, int highest)
        {
            var ally = Ally(board);
            foreach (var source in Sources)
            {
                Assert.Null(ally.MakersLimits(source, UpdateChannel.Stable));
                for (int watts = 1; watts <= 60; watts++)
                {
                    int limit = watts < lowest ? lowest : watts > highest ? highest : watts;
                    Assert.Equal(new BoostLimits(limit, limit, limit), Written(ally, watts, source, UpdateChannel.Stable));
                }
            }
        }

        [Theory]
        [InlineData("RC71LA", 10, 15, 25)]
        [InlineData("RC72LA", 13, 17, 25)]
        [InlineData("RC73YA", 13, 17, 20)] // its 25 W Turbo held to its range
        [InlineData("RC73XA", 13, 17, 25)]
        [InlineData("RC74XA", 13, 17, 25)]
        public void OnStableThePowerLevelsKeepTheirWatts(string board, int silent, int performance, int turbo)
        {
            var ally = Ally(board);
            var expected = new[] { silent, performance, turbo };
            foreach (var source in Sources)
            {
                var levels = PowerLevelRules.Watts(ally.LevelsOn(source, UpdateChannel.Stable), null, ally.MinWattsOn(UpdateChannel.Stable), ally.MaxWatts);
                Assert.Equal(expected, levels); // plugged in as on battery
                foreach (int watts in levels) Assert.Equal(BoostLimits.Level(watts), Written(ally, watts, source, UpdateChannel.Stable));
            }
            Assert.Equal(Allys.Single(a => a.Board == board).Lowest, ally.MinWattsOn(UpdateChannel.Stable));
        }

        [Theory]
        [InlineData("RC71LA", 10, 15, 25, 30)]
        [InlineData("RC72LA", 13, 17, 25, 30)]
        [InlineData("RC73YA", 6, 15, 20, 20)]
        [InlineData("RC73XA", 13, 17, 25, 35)]
        [InlineData("RC74XA", 13, 17, 25, 35)]
        public void OnExperimentalTheyHaveArmouryCrates(string board, int silent, int performance, int turbo, int plugged)
        {
            var ally = Ally(board);
            const UpdateChannel Channel = UpdateChannel.Experimental;
            Assert.Equal(new[] { silent, performance, turbo }, ally.LevelsOn(PowerSource.Battery, Channel));
            Assert.Equal(new[] { silent, performance, plugged }, ally.LevelsOn(PowerSource.Plugged, Channel));
            Assert.InRange(silent, ally.MinWattsOn(Channel), ally.MaxWatts);
            Assert.InRange(plugged, turbo, ally.MaxWatts);
            // The same steady watts Armoury Crate's limits are kept for: a level's boost is its mode's own.
            foreach (var source in Sources)
                if (ally.MakersLimits(source, Channel) is { } table)
                    Assert.Equal(table.Modes.Select(mode => mode.Steady), ally.LevelsOn(source, Channel));
        }

        [Fact]
        public void ALevelThePlayerSetIsTheSameOnBothChannelsAndPowerSources()
        {
            var ally = Ally("RC73XA");
            var set = PowerLevelRules.WithLevel(null, "turbo", 28, ally.LevelsOn(PowerSource.Battery, UpdateChannel.Experimental));
            foreach (var channel in new[] { UpdateChannel.Stable, UpdateChannel.Experimental })
                foreach (var source in Sources)
                    Assert.Equal(28, PowerLevelRules.Watts(ally.LevelsOn(source, channel), set, ally.MinWattsOn(channel), ally.MaxWatts)[2]);
        }

        [Fact]
        public void TheSameLimitBoostsOnExperimental()
        {
            // The check above would pass with boosting broken: here the same steps give the maker's limits.
            Assert.Equal(new BoostLimits(13, 19, 23), Written(Ally("RC73XA"), 13, PowerSource.Battery, UpdateChannel.Experimental));
            Assert.Equal(new BoostLimits(13, 13, 13), Written(Ally("RC73XA"), 13, PowerSource.Battery, UpdateChannel.Stable));
        }
    }
}
