using System;

namespace Scarlett.Services
{
    /// <summary>What a game's start is doing, as far as it matters for the loading screen.</summary>
    internal enum LaunchDoing
    {
        /// <summary>Scarlett makes room, or Windows starts the program.</summary>
        GettingReady,
        /// <summary>A store client or launcher is at work, or nothing is seen yet.</summary>
        WithTheStore,
        /// <summary>The game or a launcher is being updated.</summary>
        Updating,
        /// <summary>Something waits for the player's answer.</summary>
        NeedsYou,
        /// <summary>The game's own program runs, without its window.</summary>
        Starting,
        /// <summary>The game's window is up.</summary>
        Up,
        /// <summary>The start is over without a game.</summary>
        Failed,
    }

    /// <summary>Where the loading screen is.</summary>
    internal enum LaunchPlace
    {
        /// <summary>No loading screen: nothing starts, or the game has the screen.</summary>
        Gone,
        /// <summary>Over everything.</summary>
        Shown,
        /// <summary>In Scarlett's own window, below Windows' administrator prompt.</summary>
        BehindPrompt,
        /// <summary>Right behind the game's window, which minimises itself when it is covered.</summary>
        BehindGame,
        /// <summary>Put away: a launcher's window has the screen.</summary>
        Launcher,
        /// <summary>Put away: the player is on Home or in another program, and the start goes on without the screen.</summary>
        Away,
    }

    /// <summary>Whose screen it is.</summary>
    internal enum LaunchFrontOwner { Nobody, LoadingScreen, Windows, Game, Launcher, Player }

    /// <summary>What goes for one place of the loading screen.</summary>
    /// <param name="Front">Who has the screen, and with it touch and mouse.</param>
    /// <param name="Raise">The loading screen goes back over a window that covers it.</param>
    /// <param name="PushBack">Launchers' windows that put themselves on top are taken off it.</param>
    /// <param name="BringGameBack">A game that minimised itself is brought back.</param>
    /// <param name="Pad">All of the controller's buttons are the loading screen's; otherwise only Y, or none.</param>
    /// <param name="OnlyY">The controller is the launcher's, but for Y, which comes back.</param>
    internal readonly record struct LaunchRow(LaunchFrontOwner Front, bool Raise, bool PushBack, bool BringGameBack, bool Pad, bool OnlyY = false);

    /// <summary>
    /// The one table of the loading screen: for what the start does and where the screen is, who has the screen and the
    /// controller, what may be moved, and whether the start's time counts. <see cref="LaunchPlacement"/> acts on it, and
    /// nothing else moves a window or takes the focus while a game starts. No Windows calls, so it can be tested.
    /// </summary>
    internal static class LaunchTable
    {
        public static LaunchRow Of(LaunchPlace place) => place switch
        {
            LaunchPlace.Shown => new(LaunchFrontOwner.LoadingScreen, Raise: true, PushBack: true, BringGameBack: true, Pad: true),
            // Nothing is raised above Windows' question or moved behind it.
            LaunchPlace.BehindPrompt => new(LaunchFrontOwner.Windows, Raise: false, PushBack: false, BringGameBack: false, Pad: true),
            LaunchPlace.BehindGame => new(LaunchFrontOwner.Game, Raise: false, PushBack: true, BringGameBack: true, Pad: true),
            LaunchPlace.Launcher => new(LaunchFrontOwner.Launcher, Raise: false, PushBack: false, BringGameBack: false, Pad: false, OnlyY: true),
            // Launchers stay behind Home as they do behind the loading screen; over another program nothing is moved.
            LaunchPlace.Away => new(LaunchFrontOwner.Player, Raise: false, PushBack: true, BringGameBack: true, Pad: false),
            _ => new(LaunchFrontOwner.Nobody, Raise: false, PushBack: false, BringGameBack: false, Pad: false),
        };

        /// <summary>
        /// The start's time counts towards giving it up. An update and a question take as long as they take, wherever the
        /// loading screen is.
        /// </summary>
        public static bool Counts(LaunchDoing doing) => doing is not (LaunchDoing.Updating or LaunchDoing.NeedsYou);

        /// <summary>
        /// A start that was cancelled is looked after a while longer: what a store was asked for can't be taken back. Not an
        /// app, which has nothing to come back to, nor one that was cancelled before anything was asked for.
        /// </summary>
        /// <param name="asked">The store, or the game's program, was started.</param>
        public static bool StillWatched(bool asked, LaunchEnd end, bool app) => asked && end == LaunchEnd.Left && !app;

        /// <summary>
        /// The game's window comes to the front once it is up: from the loading screen, and from Home, where the player waits
        /// for it. In another program it doesn't; a notice says that it is up.
        /// </summary>
        public static bool GameTakesTheScreen(LaunchPlace place, bool onHome) => place != LaunchPlace.Away || onHome;

        /// <summary>The start is over: nothing is looked at any more.</summary>
        public static bool Over(LaunchDoing doing) => doing is LaunchDoing.Up or LaunchDoing.Failed;

        /// <summary>How long the game may be gone before the start counts as failed.</summary>
        internal static readonly TimeSpan Gone = TimeSpan.FromSeconds(30), GoneToALauncher = TimeSpan.FromMinutes(2);

        /// <summary>A program that ends sooner than this may have handed over to a launcher.</summary>
        internal static readonly TimeSpan HandsOverWithin = TimeSpan.FromSeconds(20);

        /// <summary>
        /// Some games' program ends at once, as it asks a launcher (Ubisoft's, EA's) to start the game instead. A launcher
        /// this start opened is seen and waited for; one that was open before gives no sign, so it gets longer.
        /// </summary>
        /// <param name="launcherOpenBefore">A launcher other than the game's own store was open before the start, and is now.</param>
        /// <param name="ran">How long the game's program ran.</param>
        public static TimeSpan GoneFor(bool launcherOpenBefore, TimeSpan ran) => launcherOpenBefore && ran < HandsOverWithin ? GoneToALauncher : Gone;
    }
}
