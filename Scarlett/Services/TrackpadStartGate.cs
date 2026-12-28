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

    /// <summary>What the pointer may be moved by, where Enhanced trackpad works.</summary>
    internal enum TrackpadWay
    {
        Off,
        /// <summary>Movement is sent, as a mouse makes it: the only thing that turns a game's view.</summary>
        Send,
        /// <summary>The pointer is put in its new place. No program gets an event for that, a suspended one neither.</summary>
        Place,
    }

    /// <summary>The game in front, for Enhanced trackpad.</summary>
    internal enum TrackpadGame
    {
        /// <summary>No game in front, or it is still being looked at.</summary>
        Unknown,
        /// <summary>It was looked at and has no anti-cheat, and the player didn't turn Enhanced trackpad off for it.</summary>
        Fine,
        TurnedOff,
        AntiCheat,
        /// <summary>It can't be looked at for anti-cheat.</summary>
        Unchecked,
        /// <summary>It is a stream: the game runs somewhere else.</summary>
        Stream,
    }

    /// <summary>The anti-cheat among everything that runs, in front or not. As it is by default: nobody has looked yet.</summary>
    /// <param name="AntiCheat">A game with anti-cheat, or one that can't be told, is there. One Quick Resume holds counts too. Null: not known.</param>
    /// <param name="Suspended">All of it belongs to games Quick Resume holds, seen to be suspended (<see cref="TrackpadPlaceRules.OnlySuspended"/>).</param>
    /// <param name="Unchecked">The game is only taken for one with anti-cheat, because it can't be looked at.</param>
    /// <param name="Name">Which game or anti-cheat it is, for people.</param>
    internal readonly record struct TrackpadNear(bool? AntiCheat, bool Suspended = false, bool Unchecked = false, string? Name = null)
    {
        internal static readonly TrackpadNear Nothing = new(false);
    }

    /// <summary>What <see cref="TrackpadStartGate"/> goes by, read at one moment. Null: not known (yet), which counts as no.</summary>
    /// <param name="Chosen">Settings → Controller → Enhanced trackpad, or for counting unwanted touches the palm rejection switch.</param>
    /// <param name="Device">The handheld's id ("legion-go-2").</param>
    /// <param name="Front">What is in front.</param>
    /// <param name="DesktopControls">Desktop controls (or a game's mouse controls) are on for what is in front.</param>
    /// <param name="FrontIsAdministrator">What is in front runs as administrator.</param>
    /// <param name="Near">The anti-cheat near.</param>
    /// <param name="Game">With a game in front: whether Enhanced trackpad may work in it.</param>
    internal readonly record struct TrackpadStartFacts(bool Chosen, UpdateChannel Channel, string? Device, TrackpadFront Front,
        bool DesktopControls, bool? FrontIsAdministrator, TrackpadNear Near, TrackpadGame Game = TrackpadGame.Unknown);

    /// <summary>Why Enhanced trackpad doesn't work somewhere: for the log, and for people (TrackpadStatus).</summary>
    internal enum TrackpadOff
    {
        /// <summary>It works.</summary>
        No,
        SwitchedOff,
        NotOffered,
        /// <summary>The lock screen, an approval screen, a program that can't be read.</summary>
        Unreadable,
        /// <summary>Not known yet; the answer is on its way.</summary>
        Looking,
        Administrator,
        TurnedOffInGame,
        Stream,
        /// <summary>The game in front has anti-cheat, or can't be looked at for it.</summary>
        GameAntiCheat,
        GameUnchecked,
        /// <summary>One like that runs behind the game or program in front.</summary>
        NearAntiCheat,
        NearUnchecked,
    }

    /// <summary>
    /// Where Enhanced trackpad (<see cref="TrackpadStartRules"/>) moves the pointer, and by what: on a Legion Go 2.
    /// - Over Scarlett's own screens always, over Windows itself and any program unless a game with anti-cheat runs. There it
    ///   puts the pointer in its place, which reaches no program, so a game with anti-cheat may be suspended, and behind
    ///   Scarlett's screens even running.
    /// - In a game without anti-cheat unless the player turned it off there. A game's view takes nothing but movement, and that
    ///   is sent only with no anti-cheat near: a suspended game gets it as it wakes. Next to one the pointer is placed, which
    ///   does something only in a game that shows it.
    /// - Not in a game with anti-cheat, nor over what runs as administrator: Windows gives Scarlett no reports of the trackpad
    ///   there and lets it move nothing.
    /// No Windows calls.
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

        /// <summary>What the pointer is moved by now.</summary>
        internal static TrackpadWay WayOf(TrackpadStartFacts facts) =>
            Why(facts) != TrackpadOff.No ? TrackpadWay.Off
            : facts.Front == TrackpadFront.Game && facts.Near.AntiCheat == false ? TrackpadWay.Send : TrackpadWay.Place;

        /// <summary>Why not at all; <see cref="TrackpadOff.No"/> when it works.</summary>
        internal static TrackpadOff Why(TrackpadStartFacts facts)
        {
            if (!facts.Chosen) return TrackpadOff.SwitchedOff;
            if (!Offered(facts.Channel, facts.Device)) return TrackpadOff.NotOffered;
            // Its own screens: placing reaches nobody, whatever runs behind them.
            if (facts.Front == TrackpadFront.Scarlett) return TrackpadOff.No;
            if (facts.Front == TrackpadFront.Unknown) return TrackpadOff.Unreadable;
            if (facts.FrontIsAdministrator != false) return facts.FrontIsAdministrator == true ? TrackpadOff.Administrator : TrackpadOff.Unreadable;
            if (facts.Front == TrackpadFront.Game)
                switch (facts.Game)
                {
                    case TrackpadGame.AntiCheat: return TrackpadOff.GameAntiCheat;
                    case TrackpadGame.Unchecked: return TrackpadOff.GameUnchecked;
                    // Desktop controls or its Mouse controls are on in it: the trackpad goes with them.
                    case TrackpadGame.Unknown when !facts.DesktopControls: return TrackpadOff.Looking;
                    case TrackpadGame.TurnedOff when !facts.DesktopControls: return TrackpadOff.TurnedOffInGame;
                    case TrackpadGame.Stream when !facts.DesktopControls: return TrackpadOff.Stream;
                }
            return facts.Near.AntiCheat switch
            {
                null => TrackpadOff.Looking,
                true when !facts.Near.Suspended => facts.Near.Unchecked ? TrackpadOff.NearUnchecked : TrackpadOff.NearAntiCheat,
                _ => TrackpadOff.No,
            };
        }

        /// <summary>The anti-cheat near decides, or isn't known yet: worth a look at everything that runs.</summary>
        internal static bool NeedsLook(TrackpadStartFacts facts) =>
            Why(facts with { Near = TrackpadNear.Nothing }) is TrackpadOff.No or TrackpadOff.Looking;

        /// <summary>
        /// When to look again although nothing said so, in ms; null: not at all. A game's anti-cheat, or the game itself, can
        /// close some seconds after the desktop is back, and one that isn't in the library ends without a word.
        /// </summary>
        /// <param name="looks">How many looks in a row found it in the way before this one.</param>
        internal static int? LookAgainIn(TrackpadStartFacts facts, int looks)
        {
            var why = Why(facts);
            // A look that failed, but not a game that isn't known yet: that one is told (GameControlsService.Checked).
            bool failed = why == TrackpadOff.Looking && Why(facts with { Near = TrackpadNear.Nothing }) == TrackpadOff.No;
            if (!failed && why is not (TrackpadOff.NearAntiCheat or TrackpadOff.NearUnchecked)) return null;
            return looks < 3 ? 2000 << looks : 15000;
        }

        /// <summary>The same for <see cref="TrackpadPlaceRules"/>.</summary>
        internal static TrackpadPlaceNear PlaceNear(TrackpadNear near) =>
            near.AntiCheat == false ? TrackpadPlaceNear.Nothing
            : near is { AntiCheat: true, Suspended: true } ? TrackpadPlaceNear.Suspended : TrackpadPlaceNear.Running;

        /// <summary>
        /// Whether unwanted touches are counted for palm rejection (PalmWatch): over Scarlett's own screens and with desktop
        /// controls or a game's mouse controls, never with anti-cheat near, not even suspended. <see cref="TrackpadStartFacts.Chosen"/>
        /// is its own switch then.
        /// </summary>
        internal static bool Counts(TrackpadStartFacts facts) =>
            CountsHere(facts) && facts.FrontIsAdministrator == false && facts.Near.AntiCheat == false;

        /// <summary>The part of that that is known at once.</summary>
        internal static bool CountsHere(TrackpadStartFacts facts) =>
            facts.Chosen && Offered(facts.Channel, facts.Device, ExperimentalFeature.TrackpadPalmRejection)
            && (facts.Front == TrackpadFront.Scarlett || facts.DesktopControls);

        /// <summary>
        /// The anti-cheat near: a game with it, or one that can't be looked at, is among the games running or suspended, or
        /// an anti-cheat or a protected game Scarlett doesn't have in the library is among the programs. What was seen to be
        /// suspended is told from the rest by <see cref="TrackpadPlaceRules.OnlySuspended"/>.
        /// </summary>
        internal static TrackpadNear NearOf(IReadOnlyCollection<TrackpadNearGame> games, IReadOnlyCollection<string> programs)
        {
            TrackpadNear? found = null;
            foreach (var game in games)
            {
                if (game.Vac) return new(true, Name: game.Name);
                // By itself first: a program that belongs to one game says nothing about the others.
                var verdict = AntiCheatCheck.Decide(game.Facts with { Processes = [] });
                if (!verdict.Refuse) continue;
                if (!CannotTell(verdict)) return new(true, Name: game.Name);
                found ??= new(true, Unchecked: true, Name: game.Name); // one known to have it says more
            }
            foreach (string program in programs)
                if (AntiCheatNamed(program) is { } name) return new(true, Name: name);
            // Riot's anti-cheat runs from boot on, and counts next to Riot's games only.
            foreach (var game in games)
                if (AntiCheatCheck.Decide(game.Facts with { Processes = programs }) is { Refuse: true, Fact: AntiCheatFact.Process }) return new(true, Name: game.Name);
            return found ?? TrackpadNear.Nothing;
        }

        /// <summary>Refused only because the game's folder isn't known or can't be read.</summary>
        internal static bool CannotTell(AntiCheatVerdict verdict) => verdict.Fact is AntiCheatFact.FolderUnknown or AntiCheatFact.FolderUnreadable;

        /// <summary>The anti-cheat or the protected game a program is, by its name without ".exe"; null: neither.</summary>
        internal static string? AntiCheatNamed(string program) =>
            AntiCheatCheck.MatchProcess(program, riotGame: false) ?? AntiCheatCheck.ListEntry(GameSource.Manual, "", program + ".exe")?.Name;

        /// <summary>
        /// A full-screen program that isn't in the library, looked at as a game. A Steam game that is missing there can have
        /// Valve's anti-cheat, which leaves nothing to find: it can't be told.
        /// </summary>
        internal static TrackpadGame OfProgram(AntiCheatFacts facts)
        {
            var verdict = AntiCheatCheck.Decide(facts);
            if (verdict.Refuse) return CannotTell(verdict) ? TrackpadGame.Unchecked : TrackpadGame.AntiCheat;
            return facts.Program?.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) == true ? TrackpadGame.Unchecked : TrackpadGame.Fine;
        }

        /// <summary>
        /// The folder to look through for anti-cheat, of a full-screen program that isn't in the library: the highest one that
        /// is still its own, since a game's program can sit some folders deep and its anti-cheat beside them.
        /// </summary>
        /// <param name="isShared">A folder many programs share (GameIdentity.IsShared).</param>
        internal static string? OwnFolder(string? program, Func<string, bool> isShared)
        {
            string? own = null;
            for (var folder = Parent(program); folder != null && own?.Length != folder.Length; folder = Parent(folder))
            {
                // A drive itself, and where stores and players keep their games side by side.
                if (Parent(folder) == null || isShared(folder) || Libraries.Contains(folder[(folder.LastIndexOf('\\') + 1)..])) break;
                own = folder;
            }
            return own;

            static string? Parent(string? path) => path?.LastIndexOf('\\') is int at and > 0 ? path[..at] : null;
        }

        private static readonly HashSet<string> Libraries = new(StringComparer.OrdinalIgnoreCase)
        {
            "common", "steamapps", "SteamLibrary", "Epic Games", "GOG Games", "GOG Galaxy", "XboxGames", "WindowsApps", "EA Games", "Origin Games",
            "Ubisoft Game Launcher", "games", "Program Files", "Program Files (x86)", "Programs", "Users", "Downloads", "Desktop", "Documents",
        };
    }

    /// <summary>A game that runs or is suspended, as <see cref="TrackpadStartGate.NearOf"/> looks at it.</summary>
    /// <param name="Vac">Steam lists it with Valve's anti-cheat, which leaves nothing in its folder.</param>
    internal readonly record struct TrackpadNearGame(string Name, AntiCheatFacts Facts, bool Vac = false);
}
