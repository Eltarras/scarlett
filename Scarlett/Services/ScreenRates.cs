using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// The refresh rate with VRR among its choices (<see cref="VrrRules"/>), on Windows' main screen: a choice from the
    /// menu, a game preset's, and FreeSync put back after a preset (<see cref="FreeSyncKept"/>). Any thread.
    /// </summary>
    internal static class ScreenRates
    {
        /// <summary>The driver turned down what a game's preset, or its end, asked for: the text to show. Any thread.</summary>
        public static event Action<string>? TurnedDown;

        private static readonly object Gate = new();
        // VRR was chosen in a menu and the driver takes FreeSync later: the refresh rate that follows then (0: none).
        private static int _rateAfter;
        // A game's preset waits for FreeSync the same way, its refresh rate not written yet.
        private static bool _presetWaits;
        // Said once per preset, not at every return from Home.
        private static bool _said;
        // Screens whose FreeSync the driver didn't put back this run: tried again when a preset ends, not at every change.
        private static readonly HashSet<string> _notBack = new();

        /// <summary>FreeSync as the driver has it now (null: no VRR here).</summary>
        private static bool? Now() => AmdGraphics.Read().FreeSync is { Supported: true } sync ? sync.On : null;

        /// <summary>The same for putting it back, which is still done after a switch to the Stable channel.</summary>
        private static bool? NowToPutBack() => AmdGraphics.FreeSyncToPutBack() is { Supported: true } sync ? sync.On : null;

        /// <summary>What a state of the driver's stands for in the list, at a refresh rate and resolution.</summary>
        internal static Vrr? Live(AmdGraphics.Sync sync, int w, int h, int hz) => !sync.Supported ? null
            : VrrRules.Live(true, sync.On, hz, GamePresetEdits.Rates(CommandCenterBridge.DisplayModes(), w, h).LastOrDefault());

        /// <summary>
        /// The most frames a second that make sense at a refresh rate: the rate, or with VRR a little below it
        /// (VrrRules.Ceiling). Goes by the driver's state as last read, so it never waits.
        /// </summary>
        internal static int Fastest(int hz, Vrr? vrr) =>
            vrr == Vrr.On && AmdGraphics.LastShown.FreeSync is { Supported: true } sync ? VrrRules.Ceiling(hz, sync.Max) : hz;

        /// <summary>The same for the screen as it is now, at its refresh rate <paramref name="hz"/>.</summary>
        internal static int FastestNow(int hz) => FollowsNow(hz) ? Fastest(hz, Vrr.On) : hz;

        /// <summary>VRR is what the screen has now, at its refresh rate <paramref name="hz"/>.</summary>
        internal static bool FollowsNow(int hz) => AmdGraphics.LastShown.FreeSync is { Supported: true, On: true, Max: > 0 } sync && hz >= sync.Max;

        /// <summary>
        /// A choice from the menu, put in force. The error is what to show the player; with <see cref="VrrOutcome.NotOff"/>
        /// the refresh rate is set all the same.
        /// </summary>
        /// <param name="forGame">For the running game (its preset, when one is in force), not for the normal settings.</param>
        public static (VrrOutcome Outcome, string? Error) Choose(ScreenRate choice, bool forGame)
        {
            AmdGraphics.DropFreeSync(); // one still waiting is older than this
            lock (Gate)
            {
                _presetWaits = false;
                _rateAfter = choice.Vrr ? choice.Hz : 0; // before the driver is asked: its later answer may come at once
            }
            bool? before = Now();
            bool ofPreset = forGame && GamePresets.GamePresetInForce;
            if (ofPreset && before is bool was && was != choice.Vrr) Note((kept, screen) => FreeSyncKept.Changing(kept, screen, was));

            string? refused = null;
            var outcome = VrrRules.Choose(choice, before, on => AmdGraphics.AskFreeSync(on), hz => (refused = CommandCenterBridge.SetDisplayMode(0, 0, hz)) == null);
            if (outcome != VrrOutcome.Later) lock (Gate) _rateAfter = 0;
            // The player's own normal setting now: nothing of a preset's is left to put back.
            if (!ofPreset && outcome is VrrOutcome.Done or VrrOutcome.Later or VrrOutcome.NotOff) Note(FreeSyncKept.Without);
            DebugLogger.Log($"[VRR] {choice} chosen: {outcome}");
            return (outcome, outcome switch
            {
                VrrOutcome.NotOn => L10n.Get("VrrNotOn"),
                VrrOutcome.NotOff => L10n.Format("VrrNotOff0", choice.Hz),
                VrrOutcome.RateRefused => refused,
                _ => null,
            });
        }

        /// <summary>
        /// A change the driver first turned down has ended (AmdGraphics.Retried). VRR chosen in a menu: its refresh rate now.
        /// False when the choice didn't come into force, so there is nothing to keep.
        /// </summary>
        internal static bool AfterRetry(string name, string? error)
        {
            if (name != AmdGraphics.FreeSyncName) return error == null;
            int hz;
            lock (Gate) (hz, _rateAfter) = (_rateAfter, 0);
            if (hz == 0) return true; // a fixed rate: set already, whatever became of FreeSync
            if (error != null) return false;
            if (CommandCenterBridge.SetDisplayMode(0, 0, hz) is not { } refused) return true;
            AmdGraphics.AskFreeSync(false);
            TurnedDown?.Invoke(refused);
            return false;
        }

        // ── Game presets ────────────────────────────────────────────

        /// <summary>
        /// FreeSync as a game's preset has it, before its refresh rate is written. False when that is to be left as it is:
        /// VRR was chosen and the driver hasn't turned it on.
        /// </summary>
        /// <param name="hz">The refresh rate that goes with it, for the text.</param>
        internal static bool ForPreset(Vrr vrr, int? hz)
        {
            if (VrrRules.FreeSync(vrr) is not bool on || Now() is not bool now || now == on) return true;
            Note((kept, screen) => FreeSyncKept.Changing(kept, screen, now)); // saved first: Scarlett may end right after
            switch (AmdGraphics.AskFreeSync(on, background: true))
            {
                case FreeSyncAnswer.Refused:
                    bool said;
                    lock (Gate) (said, _said) = (_said, true);
                    if (said) { }
                    else if (vrr == Vrr.On) TurnedDown?.Invoke(L10n.Get("VrrNotOn"));
                    else if (vrr == Vrr.Off && hz is int rate) TurnedDown?.Invoke(L10n.Format("VrrNotOff0", rate));
                    return vrr != Vrr.On;
                case FreeSyncAnswer.Later when vrr == Vrr.On:
                    lock (Gate) _presetWaits = true;
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// The driver may have taken what a preset waited for (AmdGraphics.Changed): true once, when FreeSync is on now and
        /// the preset's refresh rate can follow.
        /// </summary>
        internal static bool PresetCanGoOn()
        {
            lock (Gate) if (!_presetWaits) return false;
            if (AmdGraphics.IsPending(AmdGraphics.FreeSyncName)) return false;
            lock (Gate)
            {
                if (!_presetWaits) return false;
                _presetWaits = false;
            }
            return Now() == true;
        }

        /// <summary>
        /// Other settings are being written, and FreeSync, asked for before them, was still waiting: the refresh rate that
        /// would have followed (0: none). Nothing waits after this.
        /// </summary>
        internal static int StopWaiting()
        {
            lock (Gate)
            {
                _presetWaits = _said = false;
                int hz = _rateAfter;
                _rateAfter = 0;
                return hz;
            }
        }

        /// <summary>The player's normal choice, which the driver hadn't taken when a game's preset came: put in force after it.</summary>
        internal static void NormalIs(bool on) => Note((kept, screen) => FreeSyncKept.With(kept, screen, on));

        /// <summary>
        /// FreeSync on the main screen as it was before a preset changed it. True when the driver was asked. Another screen's
        /// stays kept until it is the main one again.
        /// </summary>
        /// <param name="only">Only when it is to be on, or off; null: either.</param>
        internal static bool PutBack(bool? only = null)
        {
            if (SettingsStore.Data.FreeSyncBefore.Count == 0 || MainScreen.Read() is not { } main) return false;
            FreeSyncAnswer? answer;
            bool save;
            lock (Gate)
            {
                var kept = SettingsStore.Data.FreeSyncBefore;
                if (only is bool one && (!kept.TryGetValue(main.Id, out bool before) || before != one)) return false;
                (var next, answer) = FreeSyncKept.PutBack(kept, main.Id, NowToPutBack(), on => AmdGraphics.AskFreeSync(on, background: true));
                if (next.ContainsKey(main.Id)) _notBack.Add(main.Id); // turned down, or it can't be told how it is now
                else _notBack.Remove(main.Id);
                save = !ReferenceEquals(next, kept);
                if (save) SettingsStore.Data.FreeSyncBefore = next;
            }
            if (save) SettingsStore.Save();
            if (answer == FreeSyncAnswer.Refused) TurnedDown?.Invoke(L10n.Get("VrrNotBack"));
            if (answer != null) DebugLogger.Log($"[VRR] FreeSync put back as it was before the preset: {answer}");
            return answer != null;
        }

        /// <summary>The driver took later what putting back had asked for (AmdGraphics.Changed): nothing is kept for it any more.</summary>
        internal static void NoteBack()
        {
            if (SettingsStore.Data.FreeSyncBefore.Count == 0 || GamePresets.GamePresetInForce || AmdGraphics.IsPending(AmdGraphics.FreeSyncName)) return;
            bool? now = NowToPutBack();
            Note((kept, screen) => kept.TryGetValue(screen, out bool before) && before == now ? FreeSyncKept.Without(kept, screen) : kept);
        }

        /// <summary>The main screen still has a preset's FreeSync, and putting it back hasn't been turned down this run.</summary>
        internal static bool PutBackOwed
        {
            get
            {
                var kept = SettingsStore.Data.FreeSyncBefore;
                if (kept.Count == 0 || MainScreen.Read() is not { } main) return false;
                lock (Gate) return kept.ContainsKey(main.Id) && !_notBack.Contains(main.Id);
            }
        }

        private static void Note(Func<Dictionary<string, bool>, string, Dictionary<string, bool>> change)
        {
            if (MainScreen.Read() is not { } main) return;
            lock (Gate)
            {
                var kept = SettingsStore.Data.FreeSyncBefore;
                var next = change(kept, main.Id);
                if (ReferenceEquals(next, kept)) return;
                SettingsStore.Data.FreeSyncBefore = next;
            }
            SettingsStore.Save();
        }
    }
}
