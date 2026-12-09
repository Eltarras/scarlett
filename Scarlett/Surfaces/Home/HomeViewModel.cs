using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>Where Home shows the games in Quick Resume (Settings → Quick Resume → Position).</summary>
    internal enum QuickResumePlacement
    {
        /// <summary>At the start of the row, as their own group.</summary>
        Row,

        /// <summary>In a strip of small cards above the row.</summary>
        Strip,

        /// <summary>In a panel beside the hero.</summary>
        Dock,
    }

    /// <summary>
    /// Home's model: the row (the games in Quick Resume first when they share it, then the games played last, then the Full
    /// library tile) with the tile picked, kept by game across a rebuild; the games in Quick Resume when they're in the strip
    /// or the panel instead, with the card picked; which game the hero shows; and what A and Y do. The tiles, their motion
    /// and the hero's art are the view's (HomeSurface).
    /// </summary>
    internal sealed class HomeViewModel : SurfaceModel
    {
        // Data feeds
        public const string GamesFeed = "home.games", SelectedFeed = "home.selected", InRowFeed = "home.quick-resume.in-row",
            PlacementFeed = "home.quick-resume.placement", QuickResumeFeed = "home.quick-resume",
            QuickResumeSelectedFeed = "home.quick-resume.selected", HeroFeed = "home.hero";

        // Actions
        public const string Select = "home.select", Previous = "home.previous", Next = "home.next", Open = "home.open",
            Close = "home.close", OpenLibrary = "home.library", QuickResumeSelect = "home.quick-resume.select",
            QuickResumePrevious = "home.quick-resume.previous", QuickResumeNext = "home.quick-resume.next",
            QuickResumeOpen = "home.quick-resume.open", QuickResumeClose = "home.quick-resume.close";

        /// <summary>The Full library tile's focus ID (the games' are their keys).</summary>
        public const string LibraryTileId = "home:library";

        private readonly Func<IReadOnlyList<Game>> _quickResume;
        private readonly Func<IEnumerable<Game>> _recent;
        private readonly Func<int> _recentCount;
        private readonly Func<QuickResumePlacement> _placement;
        private readonly Action<Game> _play, _close;
        private readonly Action _openLibrary;

        private List<Game> _games = new();
        private IReadOnlyList<Game> _quickResumeCards = Array.Empty<Game>();

        /// <param name="quickResume">The games in Quick Resume: the one running in the background first, then the suspended ones, the latest first.</param>
        /// <param name="recent">The games played last, the latest first.</param>
        /// <param name="recentCount">How many of them the row shows (Settings → Home), kept between 3 and 30.</param>
        /// <param name="placement">Where the games in Quick Resume go.</param>
        /// <param name="play">Returns to a game, resumes it or starts it, by its state.</param>
        /// <param name="close">Closes a running or suspended game, after a warning.</param>
        /// <param name="openLibrary">Shows the Library.</param>
        public HomeViewModel(Func<IReadOnlyList<Game>> quickResume, Func<IEnumerable<Game>> recent, Func<int> recentCount,
            Func<QuickResumePlacement> placement, Action<Game> play, Action<Game> close, Action openLibrary)
        {
            _quickResume = quickResume;
            _recent = recent;
            _recentCount = recentCount;
            _placement = placement;
            _play = play;
            _close = close;
            _openLibrary = openLibrary;

            AddFeed(GamesFeed, () => Games);
            AddFeed(SelectedFeed, () => Index);
            AddFeed(InRowFeed, () => QuickResumeInRow);
            AddFeed(PlacementFeed, () => _placement());
            AddFeed(QuickResumeFeed, () => QuickResume);
            AddFeed(QuickResumeSelectedFeed, () => QuickResumeIndex);
            AddFeed(HeroFeed, () => Hero);

            AddAction(Select, arg =>
            {
                if (arg is not int index || index < 0 || index > _games.Count) return false;
                Index = index;
                return true;
            });
            AddAction(Previous, _ =>
            {
                if (Index <= 0) return false;
                Index--;
                return true;
            });
            AddAction(Next, _ =>
            {
                if (Index >= _games.Count) return false;
                Index++;
                return true;
            });
            AddAction(Open, _ =>
            {
                if (Selected is Game game) _play(game);
                else _openLibrary();
                return true;
            });
            AddAction(Close, _ => CloseGame(Selected));
            AddAction(OpenLibrary, _ =>
            {
                _openLibrary();
                return true;
            });
            AddAction(QuickResumeSelect, arg =>
            {
                if (arg is not int index || index < 0 || index >= _quickResumeCards.Count) return false;
                QuickResumeIndex = index;
                return true;
            });
            AddAction(QuickResumePrevious, _ =>
            {
                if (QuickResumeIndex <= 0) return false;
                QuickResumeIndex--;
                return true;
            });
            AddAction(QuickResumeNext, _ =>
            {
                if (QuickResumeIndex >= _quickResumeCards.Count - 1) return false;
                QuickResumeIndex++;
                return true;
            });
            AddAction(QuickResumeOpen, _ =>
            {
                if (QuickResumeIndex >= _quickResumeCards.Count) return false;
                _play(_quickResumeCards[QuickResumeIndex]);
                return true;
            });
            AddAction(QuickResumeClose, _ =>
                CloseGame(QuickResumeIndex < _quickResumeCards.Count ? _quickResumeCards[QuickResumeIndex] : null));
        }

        /// <summary>The row's games, without the Full library tile that ends it.</summary>
        public IReadOnlyList<Game> Games => _games;

        /// <summary>The tile picked: 0 to <see cref="Games"/>' count, which is the Full library tile.</summary>
        public int Index { get; private set; }

        /// <summary>The tile picked is a game (not the Full library tile).</summary>
        public bool OnGame => Index < _games.Count;

        public Game? Selected => OnGame ? _games[Index] : null;

        /// <summary>How many games in Quick Resume lead the row (none unless they share it).</summary>
        public int QuickResumeInRow { get; private set; }

        /// <summary>The games in Quick Resume as the strip or the panel shows them (none when they're in the row).</summary>
        public IReadOnlyList<Game> QuickResume => _quickResumeCards;

        /// <summary>The card picked in the strip or the panel.</summary>
        public int QuickResumeIndex { get; private set; }

        /// <summary>The hero shows the strip or panel card the cursor came from, rather than the row's tile.</summary>
        public bool HeroFromQuickResume { get; set; }

        /// <summary>The game the hero shows: the card the cursor came from, otherwise the row's tile; null on the Full library tile.</summary>
        public Game? Hero => HeroFromQuickResume && QuickResumeIndex < _quickResumeCards.Count ? _quickResumeCards[QuickResumeIndex] : Selected;

        /// <summary>
        /// Builds the row again from the games played last and Quick Resume. The tile picked stays on its game when the game is
        /// still in the row, otherwise the first tile is picked.
        /// </summary>
        public void Refresh()
        {
            var focusedKey = Selected?.Key;
            var quick = _quickResume();
            var inQuickResume = quick.Select(x => x.Key).ToHashSet();
            var rest = _recent().Where(x => !inQuickResume.Contains(x.Key)).Take(Math.Clamp(_recentCount(), 3, 30));
            // Layout "row": Quick Resume games lead the row as their own group. Layout "strip": they're in the strip.
            bool row = _placement() == QuickResumePlacement.Row;
            QuickResumeInRow = row ? quick.Count : 0;
            _games = (row ? quick.Concat(rest) : rest).ToList();
            int idx = focusedKey == null ? -1 : _games.FindIndex(g => g.Key == focusedKey);
            Index = idx >= 0 ? idx : 0;
        }

        /// <summary>The strip or the panel shows these games now; the card picked stays in range.</summary>
        public void ShowQuickResume(IReadOnlyList<Game> games)
        {
            _quickResumeCards = games;
            if (games.Count > 0) QuickResumeIndex = Math.Clamp(QuickResumeIndex, 0, games.Count - 1);
        }

        private bool CloseGame(Game? game)
        {
            if (game == null) return false;
            _close(game);
            return true;
        }
    }
}
