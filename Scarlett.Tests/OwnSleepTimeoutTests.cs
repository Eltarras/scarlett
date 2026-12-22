using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Which hibernate timeout Windows has at each moment of a sleep. Windows counts it down by itself while Scarlett is
    /// frozen, so the wrong one there drains the battery in a bag, and the short one left behind hibernates a device in use.
    /// </summary>
    public sealed class OwnSleepTimeoutTests
    {
        // Standard: 60 s for a sleep Scarlett starts, plugged in too; 5 min on battery for one Windows starts.
        private static readonly HibernatePlan Standard = new(300, 60, true, ""), Adaptive = new(2400, 60, false, "");
        private static readonly HibernateTimes Everyday = new(300, null), Asleep = new(60, 60);

        private readonly OwnSleepTimeout _own = new();
        private HibernateTimes? _windows;
        private long _lastInput;

        /// <summary>As Hibernation.Refresh: the beat (null), "sleep", "wake", "awake" or "setting" looks at the plans.</summary>
        private void Look(string? why, HibernatePlan plan, bool onBattery = true)
        {
            bool own = _own.InForce;
            if (OwnSleepTimeout.LeaveAlone(own, why)) return;
            _windows = _own.Want(plan, own, why, onBattery);
        }

        private void Sleep(HibernatePlan plan, bool onBattery = true)
        {
            _own.Begin();
            Look("sleep", plan, onBattery);
        }

        /// <summary>The flow ended; as Hibernation.FlowOver and CheckHeld go on from there.</summary>
        private void Over(long sleptAt, HibernatePlan plan, bool onBattery = true)
        {
            if (_own.FlowOver(sleptAt, enabled: () => true) == OwnSleepTimeout.Over.Released) Look("awake", plan, onBattery);
            Used(plan, onBattery);
        }

        private void Used(HibernatePlan plan, bool onBattery = true)
        {
            if (_own.UsedSince(at => _lastInput > at) && _own.UserBack()) Look("awake", plan, onBattery);
        }

        [Fact]
        public void ASleepHasItsOwnTimeoutAndUsingTheDeviceGivesTheEverydayOneBack()
        {
            Look(null, Standard);
            Assert.Equal(Everyday, _windows);
            Sleep(Standard);
            Assert.Equal(Asleep, _windows);
            Look(null, Standard); // a beat gets through while it sleeps
            Assert.Equal(Asleep, _windows);
            _lastInput = 1200; // the press that woke it
            Over(1000, Standard);
            Assert.Equal(Everyday, _windows);
        }

        [Fact]
        public void AWakeNobodyAskedForKeepsTheTimeoutForTheSleepAfterIt()
        {
            _lastInput = 900; // before the sleep
            Sleep(Standard);
            Over(1000, Standard);
            Look("wake", Standard);
            Look(null, Standard);
            Assert.Equal(Asleep, _windows); // Windows goes back to sleep by itself with it
            _lastInput = 5000;
            Used(Standard);
            Assert.Equal(Everyday, _windows);
            Used(Standard); // once
            Assert.False(_own.InForce);
        }

        [Fact]
        public void AChangedSettingIsTakenEvenWhileASleepIsHeld()
        {
            Sleep(Standard);
            Over(1000, Standard);
            Look("setting", new HibernatePlan(2400, 900, false, "")); // a bigger budget, on battery
            Assert.Equal(new HibernateTimes(900, 900), _windows);
        }

        [Theory]
        [InlineData("wake")]
        [InlineData(null)]
        public void ALookDuringASleepNeverChangesTheTimeoutWindowsIsCounting(string? why)
        {
            var asItBegan = new HibernatePlan(1800, 1800, false, "");
            Sleep(asItBegan);
            Over(1000, asItBegan);
            Look(why, Standard); // the plan would be another one by now
            Assert.Equal(new HibernateTimes(1800, 1800), _windows);
        }

        [Fact]
        public void PluggingInDuringASleepThatBeganOnBatteryStillHibernates()
        {
            Sleep(Adaptive, onBattery: true);
            Assert.Equal(new HibernateTimes(60, 60), _windows);
            Look("setting", Adaptive, onBattery: false); // looked at again with the charger in
            Assert.Equal(new HibernateTimes(60, 60), _windows);
            // The next one begins on the charger: plugged in, Adaptive leaves Windows' own value.
            Sleep(Adaptive, onBattery: false);
            Assert.Equal(new HibernateTimes(60, null), _windows);
        }

        [Fact]
        public void ASleepThatNeverHappenedGivesItsTimeoutBackAtOnce()
        {
            Sleep(Standard);
            Over(0, Standard); // download mode was left, or the screen never went off
            Assert.Equal(Everyday, _windows);
        }

        [Fact]
        public void ASecondSleepReplacesOneStillHeld()
        {
            Sleep(Standard);
            Over(1000, Standard);
            Sleep(Standard);
            _lastInput = 1500; // the press that started this second sleep: not someone back from it
            Used(Standard);
            Assert.Equal(Asleep, _windows);
            Assert.False(_own.UserBack());
            Over(2000, Standard);
            Assert.Equal(Asleep, _windows);
        }

        [Fact]
        public void TheFlowEndingTwiceOrWithTheSettingOffHoldsNothing()
        {
            Assert.Equal(OwnSleepTimeout.Over.NotUnderWay, _own.FlowOver(1000, enabled: () => true)); // no sleep of Scarlett's
            _own.Begin();
            Assert.Equal(OwnSleepTimeout.Over.Held, _own.FlowOver(1000, enabled: () => true));
            Assert.Equal(OwnSleepTimeout.Over.NotUnderWay, _own.FlowOver(0, enabled: () => true));
            Assert.True(_own.InForce, "the second end let the held sleep go");
            _own.Clear(); // Hibernate switched off
            Assert.False(_own.InForce);
            Assert.False(_own.UsedSince(_ => true));
            _own.Begin();
            Assert.Equal(OwnSleepTimeout.Over.Released, _own.FlowOver(1000, enabled: () => false));
            Assert.False(_own.InForce);
        }

        // ── What a finished sleep is remembered as ──────────────────

        private static readonly DateTime Start = new(2026, 12, 13, 22, 0, 0);

        private static SleepRecord Remember(double minutes, bool onBattery, HibernateTimes? applied, bool? logged = null) =>
            SleepEvidence.Record(Start, minutes, onBattery, 80, wokeOnBattery: false, 78, applied, logged);

        [Theory]
        [InlineData(true, 1800)]
        [InlineData(false, 60)]
        public void TheTimeoutThatCountedIsTheOneForThePowerSourceTheSleepBeganOn(bool onBattery, int seconds)
        {
            var record = Remember(10, onBattery, new HibernateTimes(1800, 60));
            Assert.Equal(seconds, record.TimeoutSeconds);
            Assert.Equal((onBattery, false, 80.0, 78.0, 10.0), (record.OnBattery, record.WokeOnBattery, record.StartPercent, record.EndPercent, record.Minutes));
            Assert.Equal(Start, record.Start);
        }

        [Fact]
        public void WindowsOwnRecordDecidesAndTheTimeOnlyWithoutIt()
        {
            var half = new HibernateTimes(1800, null);
            Assert.False(Remember(29.9, true, half).Hibernated);
            Assert.True(Remember(30, true, half).Hibernated);
            Assert.False(Remember(300, true, half, logged: false).Hibernated); // it stayed in standby all the same
            Assert.True(Remember(5, true, half, logged: true).Hibernated);
            // No timeout of Scarlett's (plugged in, or nothing written): never guessed.
            Assert.False(Remember(600, false, half).Hibernated);
            Assert.False(Remember(600, true, null).Hibernated);
            Assert.Equal(0, Remember(600, true, null).TimeoutSeconds);
        }

        [Fact]
        public void AWrongGuessWouldChangeWhatAdaptiveLearns()
        {
            // Three hours of standby on battery at 1 %/h, with a 30 min timeout Windows didn't act on.
            var history = new List<SleepRecord>
            {
                SleepEvidence.Record(Start, 180, true, 80, true, 77, new HibernateTimes(1800, null), hibernated: false),
            };
            Assert.Equal(1.0, HibernatePlanner.DrainPerHour(history));
        }
    }
}
