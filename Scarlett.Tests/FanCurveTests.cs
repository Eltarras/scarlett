using Scarlett.Controls;
using Scarlett.Services.Power;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The player's fan curve (FanCurve): what can be set, and what may reach the firmware. The write itself needs an Ally.
    /// </summary>
    public sealed class FanCurveTests
    {
        private static readonly int[] Quiet = { 0, 0, 0, 15, 30, 45, 70, 100 };

        [Fact]
        public void ACurveIsTheTemperaturesThenTheSpeeds()
        {
            // As the Linux asus-wmi driver packs it (fan_curve_write): one byte each, the speeds from 0 to 100.
            Assert.Equal(new byte[] { 30, 40, 50, 60, 70, 80, 90, 100, 0, 10, 20, 30, 45, 60, 80, 100 }, FanCurve.Bytes(FanCurve.Fallback));
            Assert.Equal((0x00110024u, 0x00110025u), (FanCurve.CpuFan, FanCurve.GpuFan));
        }

        [Fact]
        public void NoCurveLeavesAHotChipWithoutItsFans()
        {
            var random = new Random(1);
            for (int n = 0; n < 2000; n++)
            {
                var curve = FanCurve.Fit(Enumerable.Range(0, 8).Select(_ => random.Next(-50, 200)).ToArray());
                for (int step = 0; step < 30; step++) curve = FanCurve.Stepped(curve, random.Next(8), random.Next(2) * 2 - 1);
                for (int i = 0; i < 8; i++)
                {
                    Assert.InRange(curve[i], FanCurve.Lowest[i], 100);
                    if (i > 0) Assert.True(curve[i] >= curve[i - 1]);
                }
                Assert.True(FanCurve.MayWrite(FanCurve.CpuFan, FanCurve.Bytes(curve)));
            }
            Assert.Equal(Quiet, FanCurve.Fit(new int[8]));
            Assert.Equal(100, FanCurve.Lowest[^1]);
            Assert.Equal(FanCurve.Lowest, FanCurve.Fit(FanCurve.Lowest)); // the lowest is a curve itself
        }

        [Fact]
        public void TheOtherSpeedsMakeWay()
        {
            var curve = new[] { 0, 10, 20, 30, 45, 60, 80, 100 };
            Assert.Equal(new[] { 0, 10, 20, 35, 45, 60, 80, 100 }, FanCurve.Stepped(curve, 3, +1));
            Assert.Equal(new[] { 20, 20, 20, 20, 45, 60, 80, 100 }, FanCurve.Stepped(new[] { 15, 20, 20, 20, 45, 60, 80, 100 }, 0, +1));
            Assert.Equal(new[] { 0, 25, 25, 30, 45, 60, 80, 100 }, FanCurve.Stepped(new[] { 0, 20, 20, 30, 45, 60, 80, 100 }, 1, +1));
            Assert.Equal(new[] { 0, 25, 25, 25, 45, 60, 80, 100 }, FanCurve.Stepped(new[] { 0, 30, 30, 30, 45, 60, 80, 100 }, 3, -1));
            // At the lowest or at 100 a step does nothing.
            Assert.Equal(Quiet, FanCurve.Stepped(Quiet, 5, -1));
            Assert.Equal(Quiet, FanCurve.Stepped(Quiet, 7, +1));
        }

        [Fact]
        public void NothingButACurveOfScarlettsIsSent()
        {
            var good = FanCurve.Bytes(FanCurve.Fallback);
            Assert.True(FanCurve.MayWrite(FanCurve.GpuFan, good));
            Assert.False(FanCurve.MayWrite(AsusAcpi.PerformanceMode, good));
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, new byte[16]));
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, good.Take(8).ToArray()));
            byte[] With(int at, byte value) { var bytes = good.ToArray(); bytes[at] = value; return bytes; }
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, With(13, 40)));  // too slow at 80 °C
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, With(9, 25)));   // falls as it gets warmer
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, With(15, 101)));
            Assert.False(FanCurve.MayWrite(FanCurve.CpuFan, With(7, 110)));  // another temperature
        }

        [Fact]
        public void OnlyACurveIsReadAsOne()
        {
            byte[] own = { 40, 50, 55, 60, 65, 70, 80, 90, 5, 10, 15, 20, 30, 40, 50, 60 };
            Assert.Equal(60, FanCurve.Read(own.Concat(new byte[16]).ToArray())!.Value.Speeds[7]);
            Assert.Null(FanCurve.Read(null));
            Assert.Null(FanCurve.Read(new byte[4]));
            Assert.Null(FanCurve.Read(new byte[32]));                                                  // zeros
            Assert.Null(FanCurve.Read(BitConverter.GetBytes(0x00010000).Concat(new byte[28]).ToArray())); // a presence flag
            Assert.Null(FanCurve.Read(BitConverter.GetBytes(0xFFFFFFFE).Concat(new byte[28]).ToArray())); // unsupported
        }

        [Fact]
        public void ItStartsFromTheDevicesOwnFasterFan()
        {
            int[] temperatures = { 40, 50, 60, 70, 80, 90, 95, 100 };
            var cpu = (temperatures, new[] { 0, 10, 22, 40, 60, 80, 90, 100 });
            var gpu = (temperatures, new[] { 0, 12, 20, 40, 60, 80, 90, 100 });
            Assert.Equal(new[] { 0, 0, 15, 25, 40, 60, 80, 100 }, FanCurve.Start(cpu, gpu));
            Assert.Equal(new[] { 0, 0, 10, 25, 40, 60, 80, 100 }, FanCurve.Start(cpu, null));
            Assert.Equal(FanCurve.Fallback, FanCurve.Start(null, null));
            // A device's own that is quieter than allowed while hot is raised.
            Assert.Equal(Quiet, FanCurve.Start((temperatures, new[] { 0, 0, 5, 5, 5, 5, 5, 5 })));
        }

        [Fact]
        public void ASavedCurveCountsOnlyWhole()
        {
            var start = FanCurve.Fallback;
            Assert.Equal(start, FanCurve.Of(null, start));
            Assert.Equal(start, FanCurve.Of(new[] { 50 }, start));
            Assert.Equal(Quiet, FanCurve.Of(new int[8], start)); // edited by hand: still never below the lowest
        }

        [Fact]
        public void ItIsWrittenOnceAndARefusedOneIsNotTriedAgain()
        {
            var a = FanCurve.Fit(FanCurve.Fallback);
            var b = FanCurve.Stepped(a, 3, +1);
            Assert.True(FanCurve.Due(a, written: null, refused: null));
            Assert.False(FanCurve.Due(a.ToArray(), written: a, refused: null));
            Assert.True(FanCurve.Due(b, written: a, refused: null));
            Assert.False(FanCurve.Due(a.ToArray(), written: null, refused: a));
            Assert.True(FanCurve.Due(b, written: null, refused: a));
            Assert.True(FanCurve.Due(null, written: a, refused: null)); // another fan mode: taken off
            Assert.False(FanCurve.Due(null, written: null, refused: a));
        }

        [Fact]
        public void ADragPushesTheOthersAndLetsThemComeBack()
        {
            var before = FanCurve.Fallback.ToArray(); // 0 10 20 30 45 60 80 100
            Assert.Equal(new[] { 0, 10, 20, 70, 70, 70, 80, 100 }, FanCurve.With(before, 3, 70));
            // The same drag, further down again: from the curve it began with, so nothing stays pushed.
            Assert.Equal(new[] { 0, 10, 20, 35, 45, 60, 80, 100 }, FanCurve.With(before, 3, 35));
            // Below what is allowed at 80 °C: held there, and the cooler ones come down with it.
            Assert.Equal(new[] { 0, 10, 20, 30, 45, 45, 80, 100 }, FanCurve.With(before, 5, 0));
            Assert.Equal(before, FanCurve.With(before, 7, 20)); // everything at 100 °C, whatever is asked
            Assert.Equal(new[] { 0, 10, 20, 30, 45, 60, 80, 100 }, before);
        }

        [Fact]
        public void TheGraphPutsAPointWhereADragOnItWouldFindIt()
        {
            var t = FanCurve.Temperatures;
            var plot = FanCurvePlot.In(1100, 600, t);
            Assert.Equal((plot.Left, plot.Right), (plot.X(30), plot.X(100)));
            Assert.Equal((plot.Bottom, plot.Top), (plot.Y(0), plot.Y(100)));
            Assert.Equal((plot.X(30), plot.X(100)), (plot.X(21), plot.X(108))); // off the scale: at its end
            for (int i = 0; i < t.Count; i++) Assert.Equal(i, plot.Nearest(plot.X(t[i]) + 3, t));
            Assert.Equal((0, 7), (plot.Nearest(-50, t), plot.Nearest(5000, t)));

            Assert.Equal(45, plot.Dragged(45, 0, FanCurve.Step));
            Assert.Equal(70, plot.Dragged(45, plot.Y(70) - plot.Y(45), FanCurve.Step));
            Assert.Equal(20, plot.Dragged(45, plot.Y(20) - plot.Y(45), FanCurve.Step));
            Assert.Equal((100, 0), (plot.Dragged(45, -5000, FanCurve.Step), plot.Dragged(45, 5000, FanCurve.Step)));
            // Too small to draw: nothing moves.
            var none = FanCurvePlot.In(40, 30, t);
            Assert.True(none.Empty);
            Assert.Equal(45, none.Dragged(45, -100, FanCurve.Step));
        }
    }
}
