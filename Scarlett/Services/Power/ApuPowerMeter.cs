using Scarlett.Models;
using Scarlett.Services.Devices;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The APU's power from Windows' "Energy Meter" counters, wherever this device has it (<see cref="ApuMeterRules"/>).
    /// Each reader keeps its own, since the counter gives the average since that counter was last read. Used by one
    /// thread at a time, off the UI thread: listing the meters and the first read can be slow.
    /// </summary>
    internal sealed class ApuPowerMeter : IDisposable
    {
        private const string Category = "Energy Meter", Counter = "Power";
        /// <summary>How long until a device without a reading is asked again, and one whose reading failed after working.</summary>
        private const long NoMeterMs = 60_000, FailedMs = 5_000;
        private static readonly HashSet<string> Said = new();

        private PerformanceCounter? _counter;
        private ApuMeterReadings _readings = new();
        private long _nextTry;

        /// <summary>The APU's power now (W), or null without a reading.</summary>
        internal double? Watts()
        {
            if (_counter == null && Environment.TickCount64 < _nextTry) return null;
            try
            {
                if (_counter == null)
                {
                    if (Choose() is not { } instance)
                    {
                        _nextTry = Environment.TickCount64 + NoMeterMs;
                        return null;
                    }
                    _readings = new();
                    _counter = new PerformanceCounter(Category, Counter, instance, readOnly: true);
                }
                return _readings.Take(_counter.NextValue());
            }
            catch (Exception ex)
            {
                Say($"no reading: {ex.Message}");
                Dispose();
                _nextTry = Environment.TickCount64 + (_readings.Live ? FailedMs : NoMeterMs);
                return null;
            }
        }

        public void Dispose()
        {
            try { _counter?.Dispose(); } catch { }
            _counter = null;
        }

        /// <summary>The instance to read, said in the log with what else was listed. Null when none is the APU's.</summary>
        private static string? Choose()
        {
            var instances = PerformanceCounterCategory.Exists(Category)
                ? new PerformanceCounterCategory(Category).GetInstanceNames().Where(name => name.Length > 0).ToArray()
                : Array.Empty<string>();
            bool packageIsApu = !DeviceProfile.IsLivingRoom || Handheld.Current.Family != HandheldFamily.Generic;
            string? instance = ApuMeterRules.Pick(instances, packageIsApu);
            Say(instance != null
                ? $"read from \"{Category}\" / \"{instance}\" (listed: {ApuMeterRules.Listed(instances)})"
                : $"no reading: no \"{Category}\" counter is the APU's (listed: {ApuMeterRules.Listed(instances)}); the limit check uses "
                    + "the whole device's draw. Windows' \"Power Meter\" is the battery's, not the APU's");
            return instance;
        }

        /// <summary>Each line goes in the log once, however many readers there are and however often they try again.</summary>
        private static void Say(string line)
        {
            lock (Said)
            {
                if (!Said.Add(line)) return;
            }
            DebugLogger.Log($"[Power] APU power: {line}");
        }
    }
}
