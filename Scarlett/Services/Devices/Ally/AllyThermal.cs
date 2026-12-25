using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Ally's fan profiles: <see cref="FanProfiles"/>, set through <see cref="AllyPower"/>, which checks once
    /// whether the firmware has them and writes the choice with the power limits. On the Experimental channel also the
    /// player's own curve (<see cref="FanCurve"/>), where the firmware has curves.
    /// </summary>
    internal sealed class AllyThermal : IThermalControl, IFanCurve
    {
        /// <summary>
        /// The player's curve can be chosen (ExperimentalFeature.FanCurve). Off, a saved one counts as Automatic, and one
        /// in the firmware is taken off with the next limits.
        /// </summary>
        internal static bool CurveOffered => ExperimentalFeatures.IsOn(ExperimentalFeature.FanCurve) && AllyPower.FanCurvesAvailable;

        /// <summary>The fan mode chosen, as it counts here.</summary>
        internal static string Chosen => FanProfiles.Normalize(SettingsStore.Data.FanMode, CurveOffered);

        /// <summary>The curve the fans are to follow, or null for the firmware's own.</summary>
        internal static int[]? CurveWanted => Chosen == FanProfiles.Custom ? SpeedsNow : null;

        private static int[] SpeedsNow => FanCurve.Of(SettingsStore.Data.FanCurve, AllyPower.OwnFanCurve);

        public bool Available => AllyPower.FanProfilesAvailable;
        public (string Id, string Mode, string Key)[] Choices => FanProfiles.For(CurveOffered);
        public string? Set(string? id) => AllyPower.SetFanMode(id);
        public string Normalize(string? id) => FanProfiles.Normalize(id, CurveOffered);
        public string KeyFor(string? id) => FanProfiles.KeyFor(id, CurveOffered);
        public string? UnsupportedReasonKey => null;
        public string DescriptionKey => CurveOffered ? "FanModeWithCurveDescription" : "FanModeDescription";

        public IFanCurve? Curve => CurveOffered ? this : null;
        public IReadOnlyList<int> Temperatures => FanCurve.Temperatures;
        public IReadOnlyList<int> Lowest => FanCurve.Lowest;
        public IReadOnlyList<int> Speeds => SpeedsNow;
        public bool Changed => SettingsStore.Data.FanCurve != null;
        public bool InUse => Chosen == FanProfiles.Custom;
        public bool Refused => InUse && AllyPower.FanCurveRefused;

        public void Step(int index, int dir) => Save(FanCurve.Stepped(SpeedsNow, index, dir));

        public bool Set(IReadOnlyList<int> from, int index, int speed) => Save(FanCurve.With(from, index, speed));

        public void Reset()
        {
            if (Changed) Save((List<int>?)null);
        }

        private static bool Save(int[] speeds)
        {
            if (speeds.SequenceEqual(SpeedsNow)) return false;
            Save(speeds.ToList());
            return true;
        }

        private static void Save(List<int>? speeds)
        {
            SettingsStore.Data.FanCurve = speeds;
            SettingsStore.Save();
            DebugLogger.Log($"[Power] fan curve → {(speeds == null ? "the device's own" : string.Join("/", speeds))}");
            AllyPower.FanCurveChanged();
        }
    }
}
