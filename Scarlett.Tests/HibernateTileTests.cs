using Scarlett.Services;
using Scarlett.Services.Sleep;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The Hibernate tile: only where hibernating is likely to end well, and never with a request that lost suspended games on a
    /// handheld before.
    /// </summary>
    public class HibernateTileTests
    {
        [Theory]
        [InlineData(true, null, UpdateChannel.Experimental, true)]
        [InlineData(true, null, UpdateChannel.Stable, false)]
        [InlineData(false, null, UpdateChannel.Experimental, false)] // hibernation is switched off in Windows
        // Every ROG Ally waits for the controller fix, also one Scarlett doesn't know yet.
        [InlineData(true, "RC73X", UpdateChannel.Experimental, false)]
        [InlineData(true, "RC73Y", UpdateChannel.Experimental, false)]
        [InlineData(true, "RC74X", UpdateChannel.Experimental, false)]
        [InlineData(true, "RC72L", UpdateChannel.Experimental, false)]
        [InlineData(true, "RC71L", UpdateChannel.Experimental, false)]
        [InlineData(true, "RC75Z", UpdateChannel.Experimental, false)]
        public void IsThereOnlyWhereItShouldBe(bool canHibernate, string? ally, UpdateChannel channel, bool there) =>
            Assert.Equal(there, HibernateTile.Offered(canHibernate, ally, channel));

        [Fact]
        public void WindowsIsNeverAskedDirectlyWhereThereMayBeModernStandby()
        {
            Assert.Equal(HibernateWay.AfterStandby, HibernateWays.For(true));
            Assert.Equal(HibernateWay.AfterStandby, HibernateWays.For(null)); // it couldn't be read
            Assert.Equal(HibernateWay.AtOnce, HibernateWays.For(false));
        }

        [Fact]
        public void TheOneTimePlanIsStandardsOwn()
        {
            var standard = HibernatePlanner.Plan(HibernatePlanner.Standard, new System.DateTime(2026, 12, 28, 20, 0, 0), true, 80, [], null);
            Assert.NotNull(standard);
            Assert.Equal(standard.Value.OwnSleepSeconds, HibernatePlanner.Once.OwnSleepSeconds);
            Assert.Equal(standard.Value.OwnSleepPluggedIn, HibernatePlanner.Once.OwnSleepPluggedIn);
            Assert.Equal(60, HibernatePlanner.Once.OwnSleepSeconds);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheTextSaysAMinuteOnlyWhereThereIsOneAndWarnsWithForzaOpen(bool forza)
        {
            string later = HibernateTile.DescriptionKey(HibernateWay.AfterStandby, forza), atOnce = HibernateTile.DescriptionKey(HibernateWay.AtOnce, forza);
            Assert.Contains("AMinute", later);
            Assert.DoesNotContain("AMinute", atOnce);
            Assert.Equal(forza, later.EndsWith("Forza"));
            Assert.Equal(forza, atOnce.EndsWith("Forza"));
        }
    }
}
