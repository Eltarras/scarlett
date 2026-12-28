using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>
    /// The two tests of Match the screen in games for someone with the device: whether quick changes of the lights disturb
    /// the buttons, and what the feature costs a game. Their rows in Settings → System → Lights show only while there is a file
    /// named dev-stick-lights in LocalState, looked for once.
    /// </summary>
    internal static class StickLightsTests
    {
        private static readonly Lazy<bool> Asked = new(() =>
        {
            try { return File.Exists(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "dev-stick-lights")); }
            catch { return false; }
        });

        internal static bool Offered => Asked.Value && AllyLighting.ForScreen is AllyScreenLights;
    }

    /// <summary>
    /// The buttons test: five parts of ten seconds, the first without light changes to hold the others against, then with
    /// ever more of them. The lights glide slowly between two colours; only how finely differs. The fourth part sends "set"
    /// after every change and has other colours, so the tester sees whether the lights need that.
    /// </summary>
    internal static class StickLightsButtonsTest
    {
        private const double PartSeconds = 10, GlideSeconds = 2.5;
        private static int _running;

        internal static bool Running => Volatile.Read(ref _running) == 1;
        /// <summary>What the last run showed, in words; null before one.</summary>
        internal static string? Result { get; private set; }

        /// <summary><paramref name="done"/> comes on a worker thread.</summary>
        internal static void Run(Action done)
        {
            if (Interlocked.Exchange(ref _running, 1) == 1) return;
            _ = Task.Factory.StartNew(() =>
            {
                try { Result = StickLightsTestRules.Buttons(Measure()); }
                catch (Exception ex) { Result = "Stopped after an error: " + ex.Message; }
                finally
                {
                    AllyLighting.ScreenEnds("the buttons test is over");
                    AllyScreenLights.Instance.Rest();
                    DebugLogger.Log("[ScreenLights] buttons test: " + Result);
                    Volatile.Write(ref _running, 0);
                    done();
                }
            }, TaskCreationOptions.LongRunning);
        }

        private static List<ButtonsPart> Measure()
        {
            var parts = new List<ButtonsPart>();
            uint slot = 0;
            for (uint s = 0; s < 4; s++)
                if (XInputGetState(s, out _) == 0) { slot = s; break; }
            AllyLighting.ScreenBegins();
            foreach (var (name, rate, set) in new[] { ("no changes", 0, false), ("10 a second", 10, false), ("20 a second", 20, false), ("20 a second with set", 20, true), ("30 a second", 30, false) })
            {
                var part = Part(name, rate, set, slot);
                DebugLogger.Log("[ScreenLights] buttons test, " + part.Line());
                parts.Add(part);
            }
            return parts;
        }

        private static ButtonsPart Part(string name, int rate, bool set, uint slot)
        {
            var lights = AllyScreenLights.Instance;
            var pad = new PadWatch();
            (LightBytes Left, LightBytes Right)? shown = null;
            int changes = 0, refused = 0, busy = 0;
            double slowest = 0, due = 0;
            long began = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(began).TotalSeconds is var at && at < PartSeconds)
            {
                bool there = XInputGetState(slot, out var state) == 0;
                pad.See(there ? state.Packet : null, there ? state.RightTrigger : (byte)0, Environment.TickCount64);
                if (rate > 0 && at >= due)
                {
                    due = at + 1.0 / rate;
                    double turn = 0.5 - 0.5 * Math.Cos(2 * Math.PI * at / GlideSeconds);
                    LightBytes Colour(double t) => ScreenColours.At(set ? new(0, t, 1 - t) : new(t, 0, 1 - t), StickLightingReports.MaxLevel);
                    var (left, right) = (Colour(turn), Colour(1 - turn));
                    long started = Stopwatch.GetTimestamp();
                    var result = AllyLighting.WriteScreen(() => shown is not { } now ? lights.Start(left, right)
                        : set ? lights.ChangeAndSet(now, left, right) : lights.Change(now, left, right));
                    if (shown != null) slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                    if (result == LightWrite.Taken) { shown = (left, right); changes++; }
                    else if (result == LightWrite.Busy) busy++;
                    else { refused++; shown = null; }
                }
                Thread.Sleep(4);
            }
            return new(name, pad, changes, refused, busy, slowest);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PadState { public uint Packet; public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }

        [DllImport("xinput1_4.dll")] private static extern int XInputGetState(uint slot, out PadState state);
    }

    /// <summary>
    /// The cost test: ten minutes in one scene of a game, a minute with Match the screen in games and a minute without in
    /// turns (with, without, without, with, …, so that a battery slowly running down counts the same for both), comparing the
    /// game's frames and the battery's watts. Started in Settings, it waits for the next game. UI thread.
    /// </summary>
    internal sealed class StickLightsCostTest
    {
        private const int Parts = 10;
        private const double PartSeconds = 60, SettleSeconds = 15;

        private readonly List<CostSample> _with = new(), _without = new();
        private long _began;
        private bool _running;

        /// <summary>Switched on: waiting for a game, or at it.</summary>
        internal bool Armed { get; private set; }
        /// <summary>What the last run showed, in words; null before one.</summary>
        internal string? Result { get; private set; }
        /// <summary>The lights are to be the player's own now, and the screen left alone.</summary>
        internal bool WithoutNow => _running && !With(Part);

        private double Seconds => Stopwatch.GetElapsedTime(_began).TotalSeconds;
        private int Part => (int)(Seconds / PartSeconds);
        private static bool With(int part) => part % 4 is 0 or 3;

        internal void Arm(bool on)
        {
            End();
            Armed = on;
            if (on) Result = null;
        }

        /// <summary>The game isn't in front any more, or the lights can't follow it.</summary>
        internal void Left(string why)
        {
            if (!_running) return;
            End();
            Result = $"Stopped before it was done: {why}. Try again.";
            DebugLogger.Log("[ScreenLights] cost test: " + Result);
        }

        /// <summary>Every two seconds, while the feature is on. <paramref name="following"/>: the lights follow the screen now.</summary>
        internal void Sample(bool following, int pid)
        {
            if (!Armed) return;
            if (!_running)
            {
                if (!following) return;
                _with.Clear();
                _without.Clear();
                _began = Stopwatch.GetTimestamp();
                _running = FpsService.WantedByTest = true;
                DebugLogger.Log("[ScreenLights] cost test: started");
                return;
            }
            if (Part >= Parts)
            {
                Result = StickLightsTestRules.Cost(_with, _without);
                End();
                DebugLogger.Log("[ScreenLights] cost test: " + Result);
                return;
            }
            bool with = With(Part);
            // The minute's start is left out: the lights change over, and both readings look back a few seconds.
            if (Seconds % PartSeconds < SettleSeconds || with != following) return;
            double? rate = FpsService.RateOf(new[] { pid }, pid)?.Rate;
            var sample = new CostSample(rate > 0 ? 1000 / rate : null, PowerService.SystemDrawWatts);
            (with ? _with : _without).Add(sample);
            DebugLogger.Log(FormattableString.Invariant($"[ScreenLights] cost test, part {Part + 1} {(with ? "with" : "without")}: {rate:0.0} frames a second, {sample.Watts:0.00} W"));
        }

        private void End() => Armed = _running = FpsService.WantedByTest = false;
    }
}
