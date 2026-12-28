using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>What is in front, for Enhanced trackpad.</summary>
    internal enum TrackpadFront
    {
        /// <summary>Nothing that can be told: no window, the lock screen, an approval screen, a program that can't be read.</summary>
        Unknown,
        /// <summary>One of Scarlett's own screens (a menu over a game included).</summary>
        Scarlett,
        /// <summary>Windows itself or a program that isn't a game.</summary>
        Program,
        /// <summary>A game of the library, or something that fills the screen and isn't known to be anything else.</summary>
        Game,
    }

    /// <summary>What <see cref="TrackpadStartGate"/> goes by, read at one moment. Null: not known (yet), which counts as no.</summary>
    /// <param name="Chosen">Settings → Controller → Enhanced trackpad, or for counting unwanted touches the palm rejection switch.</param>
    /// <param name="Device">The handheld's id ("legion-go-2").</param>
    /// <param name="Front">What is in front.</param>
    /// <param name="DesktopControls">Desktop controls (or a game's mouse controls) are on for what is in front.</param>
    /// <param name="FrontIsAdministrator">What is in front runs as administrator.</param>
    /// <param name="Feature">Which of the two is asked about: Enhanced trackpad, or counting for palm rejection.</param>
    /// <param name="AntiCheat">A game with anti-cheat, or one that can't be told, is running or in front. One Quick Resume holds counts too.</param>
    /// <param name="AntiCheatSuspended">All anti-cheat near belongs to games Quick Resume holds, seen to be suspended (<see cref="TrackpadPlaceRules.OnlySuspended"/>).</param>
    /// <param name="ChosenInGame">The game in front is one the player turned Enhanced trackpad on for (GameTrackpad.Enhanced).</param>
    internal readonly record struct TrackpadStartFacts(bool Chosen, UpdateChannel Channel, string? Device, TrackpadFront Front,
        bool DesktopControls, bool? FrontIsAdministrator, bool? AntiCheat, ExperimentalFeature Feature = ExperimentalFeature.EnhancedTrackpad,
        bool? AntiCheatSuspended = null, bool ChosenInGame = false);

    /// <summary>
    /// Where Enhanced trackpad (<see cref="TrackpadStartRules"/>) sends movement: on a Legion Go 2, over Scarlett's own
    /// screens, Windows itself and any program that isn't a game, and in a game with mouse controls or one it was turned on for. Not in other games, not
    /// with anti-cheat near, and not over what runs as administrator: Windows gives Scarlett no reports of the trackpad there
    /// and takes no movement from it. With a game with anti-cheat suspended by Quick Resume it sends nothing either, and moves
    /// the pointer itself instead, over Scarlett's own screens only (<see cref="Places"/>). No Windows calls.
    /// </summary>
    internal static class TrackpadStartGate
    {
        /// <summary>The Go 2, the only pad this was measured on, by LegionModel's id.</summary>
        internal const string Go2 = "legion-go-2";

        /// <summary>The Go 2's controllers' trackpad: their USB numbers in each of their modes. (A first Legion Go can share them: <see cref="Offered"/> asks for the model too.)</summary>
        internal static bool IsPad(uint vendor, uint product) => vendor == 0x17EF && product is >= 0x61EB and <= 0x61EE;

        /// <summary>Whether the setting is there at all: the Experimental channel, on a Go 2.</summary>
        internal static bool Offered(UpdateChannel channel, string? device, ExperimentalFeature feature = ExperimentalFeature.EnhancedTrackpad) =>
            device == Go2 && ExperimentalFeatures.IsOn(feature, channel);

        /// <summary>The part that is known at once; only then are the last two facts worth finding out.</summary>
        internal static bool Here(TrackpadStartFacts facts) =>
            facts.Chosen && Offered(facts.Channel, facts.Device, facts.Feature)
            && (facts.Front == TrackpadFront.Scarlett || facts.DesktopControls
                // Unwanted touches are counted where they were from the start.
                || (facts.Feature == ExperimentalFeature.EnhancedTrackpad
                    && (facts.Front == TrackpadFront.Program || (facts.Front == TrackpadFront.Game && facts.ChosenInGame))));

        /// <summary>
        /// Programs that may fill the screen and aren't games (<see cref="DesktopControls.LikelyGame"/> would take them for
        /// one): in Xbox mode the Store and Settings do, as do launchers that are controller screens.
        /// </summary>
        private static readonly HashSet<string> FullScreenPrograms = new(StringComparer.Ordinal)
        {
            "applicationframehost.exe", "systemsettings.exe", "winstore.app.exe", "gamingservicesui.exe", "xboxpcapp.exe", "xboxpcappce.exe",
            "steam.exe", DesktopControls.SteamWebHelper, "epicgameslauncher.exe", "upc.exe", "eadesktop.exe", "battle.net.exe", "galaxyclient.exe",
            "playnite.fullscreenapp.exe", "kodi.exe",
        };

        /// <summary>What a window in front is.</summary>
        /// <param name="screen">It is one of Scarlett's own screens (ScarlettScreens).</param>
        /// <param name="game">Its process belongs to a game of the library, or plays a stream.</param>
        /// <param name="window">What it says about itself (DesktopControlsService.WindowFacts).</param>
        internal static TrackpadFront FrontOf(bool screen, bool game, DesktopFacts window)
        {
            if (screen) return TrackpadFront.Scarlett;
            if (game) return TrackpadFront.Game;
            if (DesktopMap.AppName(window.ProgramPath) is not { } app || app == DesktopControls.LockScreen) return TrackpadFront.Unknown;
            // Start, Search, Task View and the like can cover the screen too.
            return DesktopControls.LikelyGame(app, window) && !FullScreenPrograms.Contains(app) && app != DesktopControls.ShellHost
                && !DesktopControls.PointerOnlyPrograms.Contains(app) && !DesktopControls.GameBarPrograms.Contains(app) ? TrackpadFront.Game : TrackpadFront.Program;
        }

        /// <summary>Whether movement may be sent now.</summary>
        internal static bool On(TrackpadStartFacts facts) => Why(facts) == null;

        /// <summary>
        /// Whether Scarlett may put the pointer in its new place itself, without sending any movement: over its own screens,
        /// while the only games with anti-cheat are suspended. Never together with <see cref="On"/>, and not for counting.
        /// </summary>
        internal static bool Places(TrackpadStartFacts facts) =>
            Here(facts) && facts.Feature == ExperimentalFeature.EnhancedTrackpad && facts.Front == TrackpadFront.Scarlett && !facts.DesktopControls
            && facts.FrontIsAdministrator == false && facts.AntiCheat == true && facts.AntiCheatSuspended == true;

        /// <summary>Why not, for the log; null when it may.</summary>
        internal static string? Why(TrackpadStartFacts facts) =>
            !facts.Chosen ? "switched off"
            : !Offered(facts.Channel, facts.Device, facts.Feature) ? "not offered here"
            : !Here(facts) ? facts.Front == TrackpadFront.Unknown ? "what is in front can't be told" : facts.Front == TrackpadFront.Game ? "in a game it isn't turned on for" : "a program without desktop controls"
            : facts.FrontIsAdministrator != false ? "the program in front runs as administrator, or can't be told"
            : facts.AntiCheat != false ? "a game with anti-cheat is running, or can't be told"
            : null;

        /// <summary>
        /// A game with anti-cheat, or one whose files can't be looked at, is among the games running, or an anti-cheat or a
        /// protected game Scarlett doesn't have in the library is among the programs.
        /// </summary>
        /// <param name="vac">Steam lists one of the games running with Valve's anti-cheat, which leaves nothing in its folder.</param>
        internal static bool AntiCheatNear(IEnumerable<AntiCheatFacts> games, IReadOnlyCollection<string> programs, bool vac = false) =>
            vac || games.Any(game => AntiCheatCheck.Decide(game with { Processes = programs }).Refuse)
            || programs.Any(program => AntiCheatCheck.MatchProcess(program, riotGame: false) != null
                || AntiCheatCheck.ListEntry(GameSource.Manual, "", program + ".exe") != null);
    }
}
