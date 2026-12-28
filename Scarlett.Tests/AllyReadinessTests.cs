using Scarlett.Services.Devices;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class AllyReadinessTests
    {
        [Fact]
        public void ColdControllerNeedsOneGreetingBeforeTheFirstProbe()
        {
            var chip = new AllyReadiness();
            int greetings = 0;
            bool Check() => chip.Check(() => greetings++, () => greetings > 0, _ => Assert.Fail("Unexpected retry"));

            Assert.True(Check());
            Assert.True(Check());
            Assert.Equal(1, greetings);
        }

        [Fact]
        public void GreetsAgainWhenTheControllerStopsResponding()
        {
            var chip = new AllyReadiness();
            bool unlocked = false;
            bool Check() => chip.Check(() => unlocked = true, () => unlocked, _ => { });

            Assert.True(Check());
            unlocked = false;
            Assert.True(Check());
        }

        [Fact]
        public void AnUnresponsiveControllerStopsAfterSixProbesAndCanRecover()
        {
            var chip = new AllyReadiness();
            int probes = 0, waits = 0, greetings = 0;
            Assert.False(chip.Check(() => greetings++, () => { probes++; return false; }, _ => waits++));
            Assert.Equal(6, probes);
            Assert.Equal(5, waits);
            Assert.Equal(1, greetings);
            Assert.True(chip.Check(() => greetings++, () => greetings == 2, _ => { }));
        }
    }
}
