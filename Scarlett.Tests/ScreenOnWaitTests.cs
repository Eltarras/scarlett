using Scarlett.Services.Sleep;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Work on the controller that waits while the screen is off (ScreenOnWait).</summary>
    public sealed class ScreenOnWaitTests
    {
        private bool _off;
        private readonly List<string> _ran = new();
        private readonly ScreenOnWait _wait;

        public ScreenOnWaitTests() => _wait = new ScreenOnWait(() => _off);

        private bool Hold(string what, string runs, out bool first) => _wait.Hold(what, () => _ran.Add(runs), out first);

        private void ScreenOn()
        {
            _off = false;
            foreach (var then in _wait.TakeAll()) then();
        }

        [Fact]
        public void WithTheScreenOnNothingWaits()
        {
            Assert.False(Hold("a", "a", out bool first));
            Assert.False(first);
            Assert.False(_wait.Any);
            ScreenOn();
            Assert.Empty(_ran);
        }

        [Fact]
        public void WithTheScreenOffItRunsOnceTheScreenIsOn()
        {
            _off = true;
            Assert.True(Hold("a", "a", out bool first));
            Assert.True(first);
            Assert.True(_wait.Any);
            Assert.Empty(_ran);
            ScreenOn();
            Assert.Equal(new[] { "a" }, _ran);
            Assert.False(_wait.Any);
            ScreenOn();
            Assert.Single(_ran);
        }

        [Fact]
        public void ManyNoticesAreOneLookAndEachKindHasItsOwn()
        {
            _off = true;
            Hold("a", "first", out _);
            Assert.True(Hold("a", "last", out bool again));
            Assert.False(again);
            Hold("b", "b", out bool other);
            Assert.True(other);
            ScreenOn();
            _ran.Sort();
            Assert.Equal(new[] { "b", "last" }, _ran);
        }

        [Fact]
        public void WhatIsLookedAtAgainWaitsAgainWhenTheScreenIsOffAgain()
        {
            _off = true;
            Hold("a", "a", out _);
            var due = _wait.TakeAll(); // the screen came on, and went off again before the look ran
            Assert.Single(due);
            Assert.True(Hold("a", "a", out bool first));
            Assert.True(first);
            ScreenOn();
            Assert.Single(_ran);
        }
    }
}
