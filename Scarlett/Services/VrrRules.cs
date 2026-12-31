using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>One entry of the refresh rate list: a fixed rate, or VRR (<see cref="Hz"/> is the highest rate then).</summary>
    internal readonly record struct ScreenRate(int Hz, bool Vrr = false) : IComparable<ScreenRate>
    {
        /// <summary>VRR comes after every fixed rate.</summary>
        public int CompareTo(ScreenRate other) => Vrr != other.Vrr ? (Vrr ? 1 : -1) : Vrr ? 0 : Hz.CompareTo(other.Hz);

        /// <summary>"VRR", or the rate in Hz.</summary>
        public override string ToString() => Vrr ? VrrRules.Name : $"{Hz} Hz";
    }

    /// <summary>What the graphics driver made of turning FreeSync on or off, by what it says afterwards.</summary>
    internal enum FreeSyncAnswer
    {
        Taken,
        /// <summary>It is as it was.</summary>
        Refused,
        /// <summary>Turned down for now: AMD Software is started and the change tried again (AmdGraphics.Retried).</summary>
        Later,
    }

    /// <summary>How a choice from the refresh rate list ended.</summary>
    internal enum VrrOutcome
    {
        Done,
        /// <summary>The driver didn't turn FreeSync on. The refresh rate wasn't touched.</summary>
        NotOn,
        /// <summary>The driver didn't turn FreeSync off. The refresh rate chosen is set all the same.</summary>
        NotOff,
        /// <summary>The refresh rate is set, or comes, once the driver has answered.</summary>
        Later,
        /// <summary>The screen didn't take the refresh rate; FreeSync is as it was before.</summary>
        RateRefused,
    }

    /// <summary>
    /// The rules of VRR as an entry of the refresh rate list, with no screen or driver behind them: VRR is FreeSync on at
    /// the highest rate the screen has, a fixed rate is FreeSync off at that rate. Linked into the tests.
    /// </summary>
    internal static class VrrRules
    {
        /// <summary>The entry's name, the same in every language.</summary>
        public const string Name = "VRR";

        /// <summary>
        /// Whether FreeSync may be read (<paramref name="on"/> null) or written. With VRR off, on the Stable channel, only to
        /// put back what a preset changed on this screen before the channel was switched, and only to that.
        /// </summary>
        /// <param name="offered">VRR is among the refresh rates here (ExperimentalFeature.VariableRefreshRate).</param>
        /// <param name="before">What is still to be put back on this screen (FreeSyncKept); null: nothing.</param>
        public static bool MayAsk(bool offered, bool? before, bool? on) =>
            offered || (before is bool kept && (on == null || on == kept));

        /// <summary>What the screen has now. Null where Scarlett can't turn VRR on and off, or the driver doesn't say.</summary>
        public static Vrr? Live(bool supported, bool? on, int hz, int highest) => !supported || on is not bool o ? null
            : !o ? Vrr.Off
            : hz > 0 && hz >= highest ? Vrr.On : Vrr.Kept;

        /// <summary>Whether FreeSync is on with <paramref name="vrr"/>; null when it isn't held.</summary>
        public static bool? FreeSync(Vrr? vrr) => vrr switch { Vrr.On or Vrr.Kept => true, Vrr.Off => false, _ => null };

        /// <summary>
        /// The VRR part of what a preset puts in force. It goes with the refresh rate, so a preset without one takes both
        /// from the normal settings. With a rate saved before Scarlett knew VRR, FreeSync stays as it normally is.
        /// </summary>
        public static Vrr? Target(PresetValues preset, PresetValues normal) =>
            preset.RefreshRate == null ? normal.Vrr
            : preset.Vrr ?? (normal.Vrr == Vrr.On ? Vrr.Kept : normal.Vrr);

        /// <summary>The list Left / Right steps through: the rates lowest first, then VRR where the screen has it.</summary>
        public static List<ScreenRate> Choices(IEnumerable<int> rates, bool vrr)
        {
            var list = rates.Where(hz => hz > 0).Distinct().OrderBy(hz => hz).Select(hz => new ScreenRate(hz)).ToList();
            if (vrr && list.Count > 0) list.Add(new ScreenRate(list[^1].Hz, true));
            return list;
        }

        /// <summary>The entry that is chosen for a rate and its VRR.</summary>
        public static ScreenRate Entry(int hz, Vrr? vrr) => new(hz, vrr == Vrr.On);

        /// <summary>The entry a preset's values show, as they apply here (GamePresetEdits.Usable), with the normal ones behind them.</summary>
        public static ScreenRate Shown(PresetValues usable, PresetValues normal) =>
            Entry(usable.RefreshRate ?? normal.RefreshRate ?? 0, Target(usable, normal));

        /// <summary>
        /// The most frames a second a game has with VRR and still stays inside what it covers: 3 below the highest rate, as
        /// players commonly set it (141 on a 144 Hz screen).
        /// </summary>
        /// <param name="covered">The highest rate VRR covers; 0 when the screen doesn't say.</param>
        public static int Ceiling(int hz, int covered) => Math.Max(0, (covered > 0 ? Math.Min(hz, covered) : hz) - 3);

        /// <summary>The VRR a choice stands for. A screen without VRR has none.</summary>
        public static Vrr? Of(ScreenRate choice, bool supported) => !supported ? null : choice.Vrr ? Vrr.On : Vrr.Off;

        /// <summary>
        /// Puts a choice in force. FreeSync comes first and the driver's answer decides: turned down, VRR changes nothing at
        /// all, so the screen is never said to have it when it hasn't. A fixed rate is set either way.
        /// </summary>
        /// <param name="before">FreeSync as it is now; null when it can't be told or the screen has none (nothing is written to it then).</param>
        /// <param name="freeSync">Turns FreeSync on or off and reads it back.</param>
        /// <param name="rate">Sets the refresh rate; false when the screen didn't take it.</param>
        public static VrrOutcome Choose(ScreenRate choice, bool? before, Func<bool, FreeSyncAnswer> freeSync, Func<int, bool> rate)
        {
            var answer = FreeSyncAnswer.Taken;
            if (before is bool was)
            {
                if (was != choice.Vrr) answer = freeSync(choice.Vrr);
            }
            else if (choice.Vrr) return VrrOutcome.NotOn;

            if (choice.Vrr && answer == FreeSyncAnswer.Refused) return VrrOutcome.NotOn;
            if (choice.Vrr && answer == FreeSyncAnswer.Later) return VrrOutcome.Later; // the rate follows once FreeSync is on
            if (!rate(choice.Hz))
            {
                // Also takes back a change that is still waiting: asked for again as it was, nothing is left to try.
                if (before is bool back && back != choice.Vrr && answer != FreeSyncAnswer.Refused) freeSync(back);
                return VrrOutcome.RateRefused;
            }
            return answer switch
            {
                FreeSyncAnswer.Refused => VrrOutcome.NotOff,
                FreeSyncAnswer.Later => VrrOutcome.Later,
                _ => VrrOutcome.Done,
            };
        }

        /// <summary>
        /// Whether the driver has FreeSync as asked, read back until it says so or the tries are used up. An answer to the
        /// write alone isn't enough, and the state may follow a moment later.
        /// </summary>
        public static bool ReadBack(bool wanted, Func<bool?> read, Action wait, int tries = 5)
        {
            for (int i = 0; i < tries; i++)
            {
                if (i > 0) wait();
                if (read() == wanted) return true;
            }
            return false;
        }
    }
}
