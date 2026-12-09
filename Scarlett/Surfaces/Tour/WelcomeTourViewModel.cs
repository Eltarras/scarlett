using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>The welcome tour's stops, in the order they come.</summary>
    internal enum TourStop { Welcome, Browse, Options, CloseOptions, System, CloseSystem, Library, BackHome, QuickResume, GameMenu, GameMenuPreview, Done }

    /// <summary>
    /// The welcome tour's model: its stops in order (the in-game menu's two only where the tour can show the menu), the stop
    /// it is at, which stops are passed over (options need a game on Home), the count it shows, what each stop points at
    /// and the physical button it asks for, and which presses go through to the launcher at each stop. The overlay, its
    /// spotlight, the arrow to the button, the menu's preview and when a stop is done are the view's (WelcomeTourSurface).
    /// </summary>
    internal sealed class WelcomeTourViewModel : SurfaceModel
    {
        // Data feeds
        public const string StopsFeed = "tour.stops", StopFeed = "tour.stop", ProgressFeed = "tour.progress",
            TargetFeed = "tour.target", ButtonFeed = "tour.button";

        // Actions
        public const string Next = "tour.next", OpenMenu = "tour.open-menu", Skip = "tour.skip";

        // What a stop points at, as TargetFeed names it.
        public const string RowTarget = "home.row", OptionsTarget = "home.options", PanelTarget = "panel",
            SystemTarget = "header.system", SidebarTarget = "gamemenu.sidebar", TabsTarget = "header.tabs",
            LibraryTarget = "library", QuickResumeTarget = "home.quick-resume";

        /// <summary>The stops' IDs, in <see cref="TourStop"/>'s order (the focus ID is "tour." and the stop's).</summary>
        private static readonly string[] StopIds =
        {
            "welcome", "browse", "options", "close-options", "system", "close-system", "library", "back-home", "quick-resume",
            "game-menu", "game-menu-preview", "done",
        };

        private readonly Func<bool> _hasGame;
        private readonly Func<string, bool> _press;
        private List<TourStop> _stops = new();

        /// <param name="hasGame">Home's hero shows a game (the options stops need one).</param>
        /// <param name="press">Does what an action does, by its ID: true when it did something.</param>
        public WelcomeTourViewModel(Func<bool> hasGame, Func<string, bool> press)
        {
            _hasGame = hasGame;
            _press = press;

            AddFeed(StopsFeed, () => _stops.Select(StopId).ToList());
            AddFeed(StopFeed, () => Running ? StopId(Stop) : null);
            AddFeed(ProgressFeed, () => Running ? Progress : null);
            AddFeed(TargetFeed, () => Running ? Target : null);
            AddFeed(ButtonFeed, () => Running ? Button : null);

            AddAction(Next, _ => Running && _press(Next));
            AddAction(OpenMenu, _ => Running && Stop is TourStop.GameMenu or TourStop.GameMenuPreview && _press(OpenMenu));
            AddAction(Skip, _ => Running && _press(Skip));
        }

        public static string StopId(TourStop stop) => StopIds[(int)stop];

        /// <summary>The tour is on screen.</summary>
        public bool Running { get; private set; }

        /// <summary>The stops, in order, the ones passed over included.</summary>
        public IReadOnlyList<TourStop> Stops => _stops;

        public int Index { get; private set; }

        public TourStop Stop => _stops[Index];

        /// <summary>Moves along the row at the Browse stop (two finish it).</summary>
        public int Moves { get; private set; }

        /// <summary>What has the cursor, by logical ID: the stop the tour is at.</summary>
        public string? FocusId => Running ? "tour." + StopId(Stop) : null;

        /// <summary>From the first stop. <paramref name="withMenu"/>: the tour can show the in-game menu here.</summary>
        public void Start(bool withMenu)
        {
            _stops = new List<TourStop> { TourStop.Welcome, TourStop.Browse, TourStop.Options, TourStop.CloseOptions,
                TourStop.System, TourStop.CloseSystem, TourStop.Library, TourStop.BackHome, TourStop.QuickResume };
            if (withMenu) _stops.AddRange(new[] { TourStop.GameMenu, TourStop.GameMenuPreview });
            _stops.Add(TourStop.Done);
            Index = 0;
            Running = true;
        }

        /// <summary>Off screen (finished, skipped, or the launcher went away).</summary>
        public void End() => Running = false;

        /// <summary>Stops that don't fit the current state (no game to show options for) are passed over.</summary>
        public bool Applies(TourStop stop) => stop switch
        {
            TourStop.Options or TourStop.CloseOptions => _hasGame(),
            _ => true,
        };

        /// <summary>The tour arrives at the stop: on past the ones that don't apply, with no moves made yet.</summary>
        public void Enter()
        {
            while (Index < _stops.Count - 1 && !Applies(Stop)) Index++;
            Moves = 0;
        }

        /// <summary>A stop follows this one (the last ends the tour).</summary>
        public bool HasNext => Index < _stops.Count - 1;

        public void Advance()
        {
            if (HasNext) Index++;
        }

        public void Moved() => Moves++;

        /// <summary>"Shown of Total", counting only the stops that apply.</summary>
        public (int Shown, int Total) Progress
        {
            get
            {
                int shown = _stops.Take(Index + 1).Count(Applies);
                int total = _stops.Count(Applies);
                return (Math.Min(shown, total), total);
            }
        }

        /// <summary>The part of the screen the stop is about (null: dim everything).</summary>
        public string? Target => Stop switch
        {
            TourStop.Browse => RowTarget,
            TourStop.Options => OptionsTarget,
            TourStop.CloseOptions => PanelTarget,
            TourStop.System => SystemTarget,
            TourStop.CloseSystem => SidebarTarget,
            TourStop.Library => TabsTarget,
            TourStop.BackHome => LibraryTarget,
            TourStop.QuickResume => QuickResumeTarget,
            _ => null,
        };

        /// <summary>
        /// The small button the stop asks for, by its name in photo-highlights.json. Only these get an arrow: the face
        /// buttons, bumpers and d-pad are easy to find, so those stay as the usual button legends.
        /// </summary>
        public string? Button => Stop switch
        {
            TourStop.Options => "Menu",
            TourStop.System => "View",
            TourStop.GameMenu => "CommandCenter",
            _ => null,
        };

        /// <summary>Which presses go through to the launcher at this stop. Everything else waits until the tour is over.</summary>
        public bool Allows(PadButton b) => Stop switch
        {
            TourStop.Browse => b is PadButton.Left or PadButton.Right,
            TourStop.Options => b is PadButton.Menu,
            TourStop.CloseOptions => b is PadButton.B or PadButton.Up or PadButton.Down,
            // In the menu: look around its list and tabs, then close it. A and Left / Right would change things.
            TourStop.CloseSystem => b is PadButton.B or PadButton.Up or PadButton.Down or PadButton.LB or PadButton.RB,
            TourStop.System => b is PadButton.View,
            TourStop.Library => b is PadButton.RB,
            TourStop.BackHome => b is PadButton.LB or PadButton.B or PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right,
            _ => false,
        };
    }
}
