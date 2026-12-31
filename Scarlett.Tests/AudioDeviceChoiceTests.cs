using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class AudioDeviceChoiceTests
    {
        private static readonly AudioDevice Speakers = new("a", "Speakers"), Headset = new("b", "Headset", AudioDeviceKind.Headphones), Tv = new("c", "TV", AudioDeviceKind.Screen);

        /// <summary>Windows, with the work it is given held back until <see cref="RunAll"/>.</summary>
        private sealed class Fake
        {
            public List<AudioDevice> Devices = new() { Speakers, Headset, Tv };
            public string? Default = "a";
            public readonly List<string> Sent = new();
            public Action<string>? OnSelect;
            public Action? OnRead;
            public readonly Queue<Action> Work = new();
            public readonly AudioDeviceChoice Choice;
            public int Failures, Reads;

            public Fake()
            {
                Choice = new AudioDeviceChoice(
                    () => { Reads++; var seen = (Devices.ToList(), Default); OnRead?.Invoke(); return seen; },
                    id => { OnSelect?.Invoke(id); Sent.Add(id); Default = id; },
                    Work.Enqueue);
                Choice.Failed += _ => Failures++;
            }

            public Fake Ready()
            {
                Choice.Refresh();
                RunAll();
                return this;
            }

            public void RunAll() { while (Work.TryDequeue(out var work)) work(); }
        }

        [Fact]
        public void NothingIsKnownUntilWindowsWasAsked()
        {
            var fake = new Fake();
            Assert.False(fake.Choice.Known);
            Assert.Empty(fake.Choice.Devices);
            Assert.Null(fake.Choice.Current);
            fake.Ready();
            Assert.True(fake.Choice.Known);
            Assert.Equal(3, fake.Choice.Devices.Count);
            Assert.Equal(Speakers, fake.Choice.Current);
        }

        [Fact]
        public void AChosenDeviceShowsAtOnceAndOnlyTheLastOneGoesOut()
        {
            var fake = new Fake().Ready();
            fake.Choice.Choose("b");
            Assert.Equal(Headset, fake.Choice.Current);
            fake.Choice.Choose("c");
            Assert.Equal(Tv, fake.Choice.Current);
            fake.RunAll();
            Assert.Equal(new[] { "c" }, fake.Sent);
            Assert.Equal(Tv, fake.Choice.Current);
        }

        [Fact]
        public void ADeviceChosenWhileAnotherIsBeingSwitchedToGoesOutLast()
        {
            var fake = new Fake().Ready();
            fake.OnSelect = id => { if (id == "b") fake.Choice.Choose("c"); };
            fake.Choice.Choose("b");
            fake.RunAll();
            Assert.Equal(new[] { "b", "c" }, fake.Sent);
            Assert.Equal("c", fake.Default);
            Assert.Equal(Tv, fake.Choice.Current);
        }

        [Fact]
        public void BackToTheFirstDeviceWhileTheSwitchRunsEndsOnTheFirst()
        {
            // Right, then at once left: Windows still says the first one is in use when it is chosen again.
            var fake = new Fake().Ready();
            fake.OnSelect = id => { if (id == "b") fake.Choice.Choose("a"); };
            fake.Choice.Choose("b");
            fake.RunAll();
            Assert.Equal(new[] { "b", "a" }, fake.Sent);
            Assert.Equal(Speakers, fake.Choice.Current);
        }

        [Fact]
        public void AReadingFromBeforeAChoiceDoesNotUndoIt()
        {
            var fake = new Fake().Ready();
            fake.OnRead = () => { fake.OnRead = null; fake.Choice.Choose("b"); };
            var shown = new List<AudioDevice?>();
            fake.Choice.Changed += () => shown.Add(fake.Choice.Current);
            fake.Choice.Refresh();
            fake.RunAll();
            Assert.All(shown, device => Assert.Equal(Headset, device));
            Assert.Equal("b", fake.Default);
        }

        [Fact]
        public void TheDeviceInUseAndOneThatHasGoneAreNotSent()
        {
            var fake = new Fake().Ready();
            fake.Choice.Choose("a");
            fake.Choice.Choose("gone");
            fake.RunAll();
            Assert.Empty(fake.Sent);
        }

        [Fact]
        public void ARefusedDeviceSaysSoAndShowsWhatWindowsHas()
        {
            var fake = new Fake().Ready();
            fake.OnSelect = _ => throw new InvalidOperationException("no");
            fake.Choice.Choose("b");
            fake.RunAll();
            Assert.Equal(1, fake.Failures);
            Assert.Equal(Speakers, fake.Choice.Current);
        }

        [Fact]
        public void ARefusalIsNotToldOnceAnotherWasChosen()
        {
            var fake = new Fake().Ready();
            fake.OnSelect = id => { if (id != "b") return; fake.Choice.Choose("c"); throw new InvalidOperationException("no"); };
            fake.Choice.Choose("b");
            fake.RunAll();
            Assert.Equal(0, fake.Failures);
            Assert.Equal(Tv, fake.Choice.Current);
        }

        [Fact]
        public void AHeadsetThatConnectsOrGoesIsFollowed()
        {
            var fake = new Fake { Devices = new() { Speakers } }.Ready();
            int changed = 0;
            fake.Choice.Changed += () => changed++;
            fake.Devices = new() { Speakers, Headset };
            fake.Default = "b"; // Windows switches to it by itself
            fake.Choice.Refresh();
            fake.RunAll();
            Assert.Equal(Headset, fake.Choice.Current);
            fake.Devices = new() { Speakers };
            fake.Default = "a";
            fake.Choice.Refresh();
            fake.RunAll();
            Assert.Equal(Speakers, fake.Choice.Current);
            Assert.Equal(2, changed);
        }

        [Fact]
        public void ManyChangesAtOnceAreOneReading()
        {
            var fake = new Fake().Ready();
            fake.Reads = 0;
            for (int i = 0; i < 6; i++) fake.Choice.Refresh(); // Windows tells of a change once per role and side
            fake.RunAll();
            Assert.Equal(1, fake.Reads);
        }

        [Fact]
        public void AReadingThatFailsKeepsWhatWasThere()
        {
            var fake = new Fake().Ready();
            fake.OnRead = () => throw new InvalidOperationException("no");
            fake.Choice.Refresh();
            fake.RunAll();
            Assert.Equal(3, fake.Choice.Devices.Count);
            Assert.Equal(Speakers, fake.Choice.Current);
        }

        [Theory]
        [InlineData(1, "Speakers")]
        [InlineData(3, "Headphones")]
        [InlineData(5, "Headphones")]
        [InlineData(9, "Screen")]
        [InlineData(10, "Speakers")]
        public void ADevicesIconGoesByItsForm(uint formFactor, string kind) => Assert.Equal(kind, AudioDevice.KindOf(formFactor).ToString());
    }
}
