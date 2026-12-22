using Scarlett.Models;
using Scarlett.Services.FrameLimiter;

namespace Scarlett.Services.MouseControls
{
    /// <summary>Who has the controller in a game: exactly one of the three.</summary>
    internal enum GameControls
    {
        /// <summary>The game itself, with its controller map.</summary>
        Own,
        /// <summary>Scarlett, as mouse and keyboard.</summary>
        Mouse,
        /// <summary>Steam Input, with a layout picked in Steam.</summary>
        SteamLayout,
    }

    /// <summary>Whether Mouse controls may run in a game.</summary>
    internal enum MouseControlsAllowed
    {
        Yes,
        /// <summary>Allowed, but the game couldn't be checked for anti-cheat: say so.</summary>
        Unchecked,
        /// <summary>The game has anti-cheat. Input sent by a program can be taken for cheating there.</summary>
        AntiCheat,
    }

    /// <summary>
    /// Which Controls choices a game has, and when Mouse controls are offered. Free of Windows calls and of the settings
    /// store so it can be tested.
    /// </summary>
    internal static class GameControlsRules
    {
        /// <summary>
        /// Mouse controls in this game. Refused with any anti-cheat <see cref="AntiCheatCheck"/> finds, and in games Steam
        /// lists with VAC, which leaves nothing in the folder. The player's "can't suspend" mark says nothing about
        /// anti-cheat and doesn't count. A folder that can't be read or isn't known is no refusal, unlike for the frame
        /// limiter, since nothing is loaded into the game; but it ends that check early, so the programs running are looked
        /// at here as well.
        /// </summary>
        public static MouseControlsAllowed ForMouse(AntiCheatFacts facts, bool vac)
        {
            if (vac) return MouseControlsAllowed.AntiCheat;
            var verdict = AntiCheatCheck.Decide(facts with { PlayerMark = false });
            if (!verdict.Refuse) return MouseControlsAllowed.Yes;
            if (verdict.Fact is not (AntiCheatFact.FolderUnreadable or AntiCheatFact.FolderUnknown)) return MouseControlsAllowed.AntiCheat;
            bool riot = AntiCheatCheck.IsRiotGame(facts);
            if (riot) return MouseControlsAllowed.AntiCheat;
            foreach (var process in facts.Processes)
                if (AntiCheatCheck.MatchProcess(process, riot) != null) return MouseControlsAllowed.AntiCheat;
            return MouseControlsAllowed.Unchecked;
        }

        /// <summary>
        /// Whether the game has the Steam layout choice: games Steam itself starts, anti-cheat or not, since Steam Input is
        /// Steam's own. Not other stores' games: Steam Input doesn't reach a game Steam didn't start.
        /// </summary>
        public static bool SteamLayoutAvailable(bool startedBySteam) => startedBySteam;

        /// <summary>
        /// Offer Mouse controls for this game: once, only where Steam lists no controller support, only while nothing was
        /// chosen, and only where they may run and the game could be checked. They never come on by themselves.
        /// </summary>
        public static bool ShouldOffer(ControllerSupport support, bool chosen, bool offeredBefore, MouseControlsAllowed allowed) =>
            support == ControllerSupport.NotListed && !chosen && !offeredBefore && allowed == MouseControlsAllowed.Yes;

        /// <summary>
        /// Mouse controls would act twice: the game takes the controller itself (fully or partly), so it needs a warning.
        /// </summary>
        public static bool MayActTwice(ControllerSupport support) => support is ControllerSupport.Partial or ControllerSupport.Full;

        /// <summary>
        /// Once, on the first start with Mouse controls: games that had desktop controls on while the switch in Settings was
        /// off had their own controls until now, since that switch counted for games too. They are taken off the list, so
        /// nothing comes on by itself. Null when there is nothing to change.
        /// </summary>
        public static DesktopControlsSettings? CarryOver(DesktopControlsSettings? settings)
        {
            if (settings == null || settings.Enabled || settings.OnGames is not { Count: > 0 }) return null;
            var copy = settings.Copy();
            copy.OnGames.Clear();
            return copy;
        }

        /// <summary>
        /// Esc is no pause in this game, so the in-game menu and Quick Resume don't press it: Mouse controls with the Desktop
        /// map, which is how a browser in the Games tab runs (Esc leaves its full screen or stops a page loading). In a game
        /// with a layout made for games Esc pauses, as in any other.
        /// </summary>
        public static bool KeepsEscBack(GameControls inUse, string? layout) =>
            inUse == GameControls.Mouse && MouseLayouts.Get(layout).Id == MouseLayouts.SameAsDesktop;

        /// <summary>
        /// The choice in use. Mouse controls that may no longer run (an update brought anti-cheat) and a Steam layout for a
        /// game Steam doesn't start both leave the game its own controls.
        /// </summary>
        public static GameControls InUse(GameControls chosen, MouseControlsAllowed allowed, bool startedBySteam) => chosen switch
        {
            GameControls.Mouse when allowed != MouseControlsAllowed.AntiCheat => GameControls.Mouse,
            GameControls.SteamLayout when SteamLayoutAvailable(startedBySteam) => GameControls.SteamLayout,
            _ => GameControls.Own,
        };
    }
}
