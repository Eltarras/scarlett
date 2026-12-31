using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What Windows does at a nearly empty battery, as the log says it. Only ever read.</summary>
    public sealed class CriticalBatteryTests
    {
        private static readonly Guid Silent = new(1, 0, 0, new byte[8]), Performance = new(2, 0, 0, new byte[8]), Turbo = new(3, 0, 0, new byte[8]);

        private sealed class Windows : IPowerPlanStore
        {
            private readonly Guid? _active;
            private readonly Dictionary<Guid, (uint, uint)?> _values;
            public Windows(Guid? active, params (Guid Plan, (uint, uint)? Values)[] plans)
            {
                _active = active;
                _values = plans.ToDictionary(p => p.Plan, p => p.Values);
            }
            public IReadOnlyList<Guid> Plans() => _values.Keys.ToList();
            public Guid? ActivePlan() => _active;
            public (uint Ac, uint Dc)? Read(Guid plan) => _values[plan];
            public bool Write(Guid plan, uint ac, uint dc) => throw new InvalidOperationException("never written");
            public void Apply(Guid plan) => throw new InvalidOperationException("never applied");
        }

        [Fact]
        public void OneLineWhenEveryPlanIsTheSame() =>
            Assert.Equal("hibernate at 5% plugged in, sleep at 4% on battery, the same in all 2 power plans", CriticalBattery.Describe(
                new Windows(Silent, (Silent, (2, 1)), (Turbo, (2, 1))), new Windows(Silent, (Silent, (5, 4)), (Turbo, (5, 4)))));

        [Fact]
        public void ASinglePlanIsNotCompared() =>
            Assert.Equal("do nothing at 2% plugged in, shut down at 3% on battery",
                CriticalBattery.Describe(new Windows(Silent, (Silent, (0, 3))), new Windows(Silent, (Silent, (2, 3)))));

        [Fact]
        public void PlansThatDifferAreSaidToo() =>
            Assert.Equal("sleep at 5% plugged in, sleep at 5% on battery; other power plans: 1 with do nothing at 5% plugged in, sleep at 5% on battery; 1 with values that can't be read",
                CriticalBattery.Describe(new Windows(Performance, (Silent, (0, 1)), (Performance, (1, 1)), (Turbo, null)),
                    new Windows(Performance, (Silent, (5, 5)), (Performance, (5, 5)), (Turbo, (5, 5)))));

        [Fact]
        public void AnActionThisVersionDoesNotKnowKeepsItsNumber() =>
            Assert.StartsWith("action 7 at 5% plugged in", CriticalBattery.Describe(new Windows(Silent, (Silent, (7, 1))), new Windows(Silent, (Silent, (5, 5)))));

        [Fact]
        public void NothingWhenTheActivePlanCannotBeRead()
        {
            Assert.Null(CriticalBattery.Describe(new Windows(null, (Silent, (1, 1))), new Windows(null, (Silent, (5, 5)))));
            Assert.Null(CriticalBattery.Describe(new Windows(Silent, (Silent, null)), new Windows(Silent, (Silent, (5, 5)))));
            Assert.Null(CriticalBattery.Describe(new Windows(Silent, (Silent, (1, 1))), new Windows(Silent, (Silent, null))));
        }
    }
}
