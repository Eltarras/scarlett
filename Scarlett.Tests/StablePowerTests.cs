using Scarlett.Services;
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

        [Fact]
        public void TheSameLimitBoostsOnExperimental()
        {
            // The check above would pass with boosting broken: here the same steps give the maker's limits.
            Assert.Equal(new BoostLimits(13, 19, 23), Written(Ally("RC73XA"), 13, PowerSource.Battery, UpdateChannel.Experimental));
            Assert.Equal(new BoostLimits(13, 13, 13), Written(Ally("RC73XA"), 13, PowerSource.Battery, UpdateChannel.Stable));
        }
    }
}
