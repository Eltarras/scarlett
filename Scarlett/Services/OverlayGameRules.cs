using Scarlett.Models;
using System;

namespace Scarlett.Services
{
    /// <summary>What the window in front is to the performance overlay (<see cref="OverlayGameRules.For"/>).</summary>
    internal enum OverlayFront
    {
        /// <summary>A game: the overlay belongs over it.</summary>
        Game,
        /// <summary>Something that comes and goes over a game without the game being left: Game Bar, Start, Alt + Tab, or nothing while the focus changes hands.</summary>
        Passing,
        /// <summary>The desktop or an app.</summary>
        Other,
    }

    /// <summary>
    /// Whether the performance overlay is over a game, for the setting "Only in games" (ScarlettSettingsData.OverlayOnlyInGames).
    /// A game is one from the library, in a window or not, or an unknown program that covers its whole screen, as desktop
    /// controls tell a game from an app (<see cref="DesktopControls.LikelyGame"/>). A game outside the library in a window
    /// can't be told from an app: the setting is turned off for those. Pure, so it can be tested; OverlayService gathers
    /// the facts.
    /// </summary>
    internal static class OverlayGameRules
    {
        /// <summary>
        /// How long the overlay shows outside a game after its style, position or size was changed in Quick access or the
        /// widget: chosen over the desktop, a change could not be seen at all.
        /// </summary>
        public const long PreviewMs = 5000;

        /// <summary>Streams a game full screen. Desktop controls count it with the controller-first apps (the Xbox app, Kodi), but what it shows is played.</summary>
        private const string Moonlight = "moonlight.exe";

        /// <summary>
        /// The name of the game an entry is, for <see cref="DesktopFacts.KnownGame"/>; null for an app or none.
        /// <paramref name="stream"/>: it is a game streamed from an Xbox or the cloud (Streaming.StreamSession), which is an
        /// app everywhere else, so nothing suspends it, but what it shows is played.
        /// </summary>
        public static string? PlayedName(Game? entry, bool stream) => entry != null && (stream || !entry.IsApp) ? entry.Name : null;

        /// <summary>What a window in front is. <paramref name="libraryApp"/>: it belongs to an app of the library, which the player said is no game.</summary>
        public static OverlayFront For(DesktopFacts facts, bool libraryApp)
        {
            if (facts.KnownGame != null) return OverlayFront.Game;
            if (facts.ProcessId <= 4) return OverlayFront.Passing;
            // A program that can't be read: some anti-cheat keeps a game's process closed to others.
            if (DesktopMap.AppName(facts.ProgramPath) is not { } app) return facts.FullScreen ? OverlayFront.Game : OverlayFront.Other;
            if (DesktopControls.GameBarPrograms.Contains(app) || DesktopControls.WindowsSurface(app, facts) || app == DesktopControls.ShellHost
                || facts.WindowClass != null && DesktopControls.SwitcherClasses.Contains(facts.WindowClass)) return OverlayFront.Passing;
            if (libraryApp || app == DesktopControls.LockScreen) return OverlayFront.Other;
            if (app != Moonlight && DesktopControls.ControllerNative(app, facts)) return OverlayFront.Other;
            return DesktopControls.LikelyGame(app, facts) ? OverlayFront.Game : OverlayFront.Other;
        }

        /// <summary>
        /// Whether a game is being played, from what is in front now and the game that was in front last.
        /// <paramref name="gameUp"/>: that game's window is still on screen (not closed, not minimized; false without one).
        /// <paramref name="otherScreen"/>: what is in front now is on another screen than that game, which is still in view.
        /// </summary>
        public static bool Playing(OverlayFront front, bool gameUp, bool otherScreen) => front switch
        {
            OverlayFront.Game => true,
            OverlayFront.Passing => gameUp,
            _ => gameUp && otherScreen,
        };
    }
}
