using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>What decides whether the lights follow the screen now.</summary>
    internal readonly record struct ScreenLightsState
    {
        /// <summary>The Experimental channel has it (ExperimentalFeature.StickLightsMatchScreen).</summary>
        public bool Offered { get; init; }
        public bool SafeStart { get; init; }
        /// <summary>The lights for the power source now (LightsBySource): null while Scarlett leaves them alone.</summary>
        public StickLighting? Lighting { get; init; }
        /// <summary>Scarlett can change this controller's lights often enough (IControllerLights.ForScreen).</summary>
        public bool Supported { get; init; }
        /// <summary>Another app that has the lights.</summary>
        public string? HeldBy { get; init; }
        public StickLightingPath Path { get; init; }
        public bool InGame { get; init; }
        public bool MenuOpen { get; init; }
        public bool Asleep { get; init; }
        public bool ScreenOff { get; init; }
        public bool OnBattery { get; init; }
        public int BatteryPercent { get; init; }
        public bool EnergySaver { get; init; }
        /// <summary>The screen couldn't be read in this game.</summary>
        public bool Unreadable { get; init; }
    }

    /// <summary>When the lights follow the screen (Match the screen in games). Pure: the tests check it.</summary>
    internal static class ScreenLightRules
    {
        /// <summary>Below this much battery the lights go back to the chosen ones.</summary>
        internal const int LowBattery = 20;

        /// <summary>Switched on for a power source that counts. False: nothing of it runs, not even the wait for a game.</summary>
        internal static bool Wanted(ScarlettSettingsData d) =>
            d.StickLighting is { On: true, MatchScreen: true }
            || (d.SeparateBatteryLights && d.StickLightingBattery is { On: true, MatchScreen: true });

        /// <summary>Why the lights don't follow the screen now (for the log), or null when they do.</summary>
        internal static string? WhyNot(in ScreenLightsState s)
        {
            if (!s.Offered) return "not on this channel";
            if (s.SafeStart) return "a safe start";
            if (!s.Supported) return "not on this controller";
            if (s.Lighting is not { On: true, MatchScreen: true }) return "switched off";
            if (s.HeldBy is { } app) return $"{app} has the lights";
            if (s.Path == StickLightingPath.LampArray) return "the lights are set through Windows Dynamic Lighting";
            if (s.Path != StickLightingPath.Aura) return "the lights haven't been looked at yet";
            if (s.Asleep) return "sleep";
            if (s.ScreenOff) return "the screen is off for download mode";
            if (s.MenuOpen) return "menu open";
            if (!s.InGame) return "not in a game";
            if (s.OnBattery && s.BatteryPercent < LowBattery) return $"battery below {LowBattery}%";
            if (s.EnergySaver) return "Energy saver is on";
            if (s.Unreadable) return "the screen can't be read in this game";
            return null;
        }

        /// <summary>The lights gave the controller trouble: off for both power sources, with a note until the player switches it on again.</summary>
        internal static void SwitchOffForTrouble(ScarlettSettingsData d)
        {
            if (d.StickLighting != null) d.StickLighting.MatchScreen = false;
            if (d.StickLightingBattery != null) d.StickLightingBattery.MatchScreen = false;
            d.StickLightsScreenTrouble = true;
        }
    }

    /// <summary>What became of a change of the lights.</summary>
    internal enum LightWrite
    {
        Taken,
        /// <summary>The controller was being written to by something else (the buttons go first): left out, not kept for later.</summary>
        Busy,
        /// <summary>The controller isn't there or doesn't answer yet, which can be for any reason: tried again a second later.</summary>
        Missing,
        /// <summary>The controller was there and refused it.</summary>
        Refused,
    }

    /// <summary>
    /// Watches whether changing the lights troubles the controller, whose chip also has the buttons. Any trouble that could
    /// be the lights' doing ends Match the screen in games, until the player switches it on again: better a feature off for
    /// nothing than a button lost in a game. Times in milliseconds. Pure: the tests check it. One thread at a time.
    /// </summary>
    internal sealed class LightsGuard
    {
        /// <summary>What counts together.</summary>
        internal const long WindowMs = 60_000;
        /// <summary>One refusal happens (a controller that just started again); this many don't.</summary>
        internal const int MostRefused = 3;
        /// <summary>A write normally takes a few ms. For as long as one takes, a change of the buttons' mapping waits.</summary>
        internal const double SlowMs = 50;
        internal const int MostSlow = 5;
        /// <summary>A controller back this soon after the lights changed may have gone because of them.</summary>
        internal const long AfterChangeMs = 10_000;
        /// <summary>Scarlett switched the controller off or on itself: it takes up to ten seconds to be back.</summary>
        internal const long AfterSwitchMs = 20_000;

        private readonly Queue<long> _refused = new(), _slow = new();

        /// <summary>A change was tried. Returns what is wrong, or null.</summary>
        internal string? Wrote(LightWrite result, double took, long now)
        {
            if (result == LightWrite.Refused && Count(_refused, now) >= MostRefused)
                return $"the controller refused {MostRefused} changes of the lights within a minute";
            if (result is LightWrite.Taken or LightWrite.Refused && took >= SlowMs && Count(_slow, now) >= MostSlow)
                return $"{MostSlow} changes of the lights took {SlowMs:0} ms or longer within a minute";
            return null;
        }

        private static int Count(Queue<long> times, long now)
        {
            times.Enqueue(now);
            while (now - times.Peek() > WindowMs) times.Dequeue();
            return times.Count;
        }

        /// <summary>
        /// The built-in controller arrived in the middle of a game, so it had gone: whether that may be the lights' doing.
        /// Not when Scarlett switched it itself or the device just woke, both of which bring it back too.
        /// </summary>
        internal static bool LostByLights(long now, long? changedAt, long? switchedAt, bool afterWake) =>
            changedAt is { } changed && now - changed <= AfterChangeMs
            && !(switchedAt is { } switched && now - switched <= AfterSwitchMs)
            && !afterWake;
    }
}
