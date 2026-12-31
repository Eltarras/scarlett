using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What repeats every few seconds gets a line the first time and when it changes (<see cref="LogOnce"/>), and who uses it.</summary>
    public class LogOnceTests
    {
        [Fact]
        public void TheSameIsNewsOnceAndAChangeIsNewsAgain()
        {
            var log = new LogOnce();
            Assert.True(log.IsNews("sensor", "1", 0, out _));
            for (int second = 1; second <= 100; second++) Assert.False(log.IsNews("sensor", "1", second * 1000, out _));
            Assert.True(log.IsNews("sensor", "5", 101_000, out int repeats));
            Assert.Equal(100, repeats);
            Assert.True(log.IsNews("sensor", "1", 102_000, out repeats)); // back to the first error: a change too
            Assert.Equal(0, repeats);
        }

        [Fact]
        public void EachThingIsKnownByItself()
        {
            var log = new LogOnce();
            Assert.True(log.IsNews("processor", "1", 0, out _));
            Assert.True(log.IsNews("fan", "1", 0, out _));
            Assert.False(log.IsNews("processor", "1", 0, out _));
        }

        [Fact]
        public void WhatIsOverIsSaidOnceAndStartsAfresh()
        {
            var log = new LogOnce();
            Assert.False(log.IsOver("sensor", out _));
            log.IsNews("sensor", "1", 0, out _);
            log.IsNews("sensor", "1", 1000, out _);
            Assert.True(log.IsOver("sensor", out int repeats));
            Assert.Equal(1, repeats);
            Assert.False(log.IsOver("sensor", out _));
            Assert.True(log.IsNews("sensor", "1", 2000, out _));
        }

        [Fact]
        public void AfterAPauseTheSameIsNewsAgain()
        {
            var log = new LogOnce(againAfterMs: 60_000);
            Assert.True(log.IsNews("limit", "17", 0, out _));
            // Written every six seconds for ten minutes: the pause counts from the last write, not from the last line.
            for (int at = 6000; at <= 600_000; at += 6000) Assert.False(log.IsNews("limit", "17", at, out _));
            Assert.True(log.IsNews("limit", "17", 660_000, out _));
        }

        // ── The lines themselves. The log is shared with tests that run beside these: each uses a device of its own. ──

        private static List<string> Lines(string about, Action act)
        {
            var lines = new List<string>();
            void Listen(string line) { lock (lines) if (line.Contains(about)) lines.Add(line); }
            DebugLogger.Logged += Listen;
            try { act(); }
            finally { DebugLogger.Logged -= Listen; }
            return lines;
        }

        private const uint Read = 0x53545344, Write = 0x53564544;

        [Fact]
        public void ASensorThatFailsEverySecondGetsOneLineThatNamesIt()
        {
            var ask = BitConverter.GetBytes(0x00AA0001u);
            Assert.Equal(new[] { "[ACPI] reading 0x00AA0001 failed: error 1 (said once)" },
                Lines("0x00AA0001", () => { for (int i = 0; i < 90; i++) AsusAcpi.LogCall(Read, ask, 1); }));
            Assert.Equal(new[] { "[ACPI] reading 0x00AA0001 failed: error 6 (said once)", "[ACPI] reading 0x00AA0001 works again after 2 failed" },
                Lines("0x00AA0001", () =>
                {
                    AsusAcpi.LogCall(Read, ask, 6);
                    AsusAcpi.LogCall(Read, ask, 6);
                    AsusAcpi.LogCall(Read, ask, null);
                    AsusAcpi.LogCall(Read, ask, null);
                }));
        }

        [Fact]
        public void AWriteThatFailsIsSaidEveryTime()
        {
            var ask = BitConverter.GetBytes(0x00AA0002u).Concat(BitConverter.GetBytes(80)).ToArray();
            Assert.Equal(3, Lines("0x00AA0002", () => { for (int i = 0; i < 3; i++) AsusAcpi.LogCall(Write, ask, 1); }).Count);
        }

        [Fact]
        public void ALimitGetsALineWhenItChangesAndEveryTimeItIsRefused()
        {
            string limit = $"0x{AsusAcpi.SustainedLimit:X8}";
            Assert.Equal(new[] { $"[ACPI] set {limit} = 17 → 1", $"[ACPI] set {limit} = 25 → 1 (the one before was written 2 more times)" },
                Lines(limit, () =>
                {
                    foreach (var (watts, at) in new[] { (17, 0), (17, 6000), (17, 12_000), (25, 18_000), (25, 24_000) })
                        AsusAcpi.LogWrite(AsusAcpi.SustainedLimit, watts, 1, at);
                }));
            Assert.Equal(new[] { $"[ACPI] set {limit} = 5 → 0", $"[ACPI] set {limit} = 5 → 0", $"[ACPI] set {limit} = 5 → no answer", $"[ACPI] set {limit} = 5 → no answer",
                    $"[ACPI] set {limit} = 5 → 1" },
                Lines(limit, () =>
                {
                    int at = 30_000;
                    foreach (int? answer in new int?[] { 0, 0, null, null, 1, 1 }) AsusAcpi.LogWrite(AsusAcpi.SustainedLimit, 5, answer, at += 6000);
                }).Select(l => l.Split(" (")[0]));
        }

        [Fact]
        public void EveryOtherSettingIsLoggedEachTime() =>
            Assert.Equal(2, Lines("0x00AA0003", () => { for (int i = 0; i < 2; i++) AsusAcpi.LogWrite(0x00AA0003, 80, 1, i); }).Count);

        // ── A sensor that isn't there ──

        [Fact]
        public void ASensorThatNeverAnswersIsAskedLessOften()
        {
            var sensor = new SilentSensor();
            int asked = 0;
            for (long now = 0; now < 300_000; now += 1000)
            {
                if (!sensor.MayAsk(now)) continue;
                asked++;
                sensor.Asked(answered: false, now);
            }
            Assert.InRange(asked, SilentSensor.Tries, SilentSensor.Tries + 300_000 / (int)SilentSensor.RestMs);
        }

        [Fact]
        public void ASensorThatAnsweredOnceIsAlwaysAsked()
        {
            var sensor = new SilentSensor();
            // Not ready at first: found at the next look, and every second from then on.
            for (int i = 0; i < SilentSensor.Tries; i++) { Assert.True(sensor.MayAsk(i * 1000)); sensor.Asked(false, i * 1000); }
            Assert.False(sensor.MayAsk(5000));
            Assert.True(sensor.MayAsk(4000 + SilentSensor.RestMs));
            sensor.Asked(true, 34_000);
            for (long now = 35_000; now < 95_000; now += 1000) { Assert.True(sensor.MayAsk(now)); sensor.Asked(false, now); }
        }
    }
}
