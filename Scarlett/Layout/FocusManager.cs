using Scarlett.Services;
using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>
    /// Where the cursor is: on one of the frame's regions (the header's buttons) or on one of the showing screen's, by
    /// the region's ID, and its place in that region. Only the hero's buttons use the place (Play is 0, Options 1); every
    /// other region keeps its own pick (the row's tile, the card, the rail's section) in its model.
    /// </summary>
    internal readonly record struct FocusSpot(bool InFrame, string Region, int Place = 0)
    {
        /// <summary>"buttons", "buttons:1": how the tests write a spot.</summary>
        public override string ToString() => Place > 0 ? $"{Region}:{Place}" : Region;
    }

    /// <summary>A region the cursor can be on: its ID, the part it is (when it is a part) and its named moves.</summary>
    internal sealed record FocusRegion(string Id, string? Name, IReadOnlyDictionary<string, IReadOnlyList<MoveTarget>> Moves);

    /// <summary>
    /// One set of regions the cursor moves between: the frame's (from <c>shell.json</c>) or one screen's (from its
    /// layout, or written in code for a screen without one yet, <see cref="ScreenRegions"/>). It holds the regions and
    /// their moves, the region the screen starts on, where the cursor lands coming in from the frame, and three
    /// questions only the screen can answer, asked when a move looks for its target: whether a region is showing,
    /// whether a move's <c>when</c> holds (read from the screen's feeds), and how many places a region has. A region
    /// without an ID can't be named by a move, so it isn't one here.
    /// </summary>
    internal sealed class FocusGraph
    {
        private readonly Dictionary<string, FocusRegion> _regions = new(StringComparer.Ordinal);
        private readonly Func<string, bool>? _showing;
        private readonly Func<LayoutWhen, bool>? _holds;
        private readonly Func<string, int>? _places;

        /// <param name="regions">The regions, by their IDs (the first of two with one ID is kept).</param>
        /// <param name="start">The region the screen starts on: where showing a tab, and a move into it that names no entry, put the cursor.</param>
        /// <param name="enter">Where the cursor lands coming in from the frame, by the move's name.</param>
        /// <param name="showing">Whether a region is on screen now; without it every region is.</param>
        /// <param name="holds">Whether a move's <c>when</c> holds now; without it every one does.</param>
        /// <param name="places">How many places a region has (the hero's buttons: 2 while Options shows); without it, one each.</param>
        public FocusGraph(IEnumerable<FocusRegion> regions, string? start, IReadOnlyDictionary<string, IReadOnlyList<MoveTarget>>? enter = null,
            Func<string, bool>? showing = null, Func<LayoutWhen, bool>? holds = null, Func<string, int>? places = null)
        {
            foreach (var region in regions) _regions.TryAdd(region.Id, region);
            Start = start;
            Enter = enter ?? LayoutNode.NoMoves;
            _showing = showing;
            _holds = holds;
            _places = places;
        }

        /// <summary>The regions of a resolved layout, its start (or <paramref name="start"/> when the layout names none) and its entries.</summary>
        public static FocusGraph FromPlan(LayoutPlan plan, string? start = null, Func<string, bool>? showing = null, Func<LayoutWhen, bool>? holds = null,
            Func<string, int>? places = null)
        {
            var regions = new List<FocusRegion>();
            foreach (var region in plan.Regions)
                if (region.Id != null) regions.Add(new FocusRegion(region.Id, region.Name, region.Moves));
            return new FocusGraph(regions, plan.FocusStart ?? start, plan.FocusEnter, showing, holds, places);
        }

        public string? Start { get; }

        public IReadOnlyDictionary<string, IReadOnlyList<MoveTarget>> Enter { get; }

        public IReadOnlyCollection<FocusRegion> Regions => _regions.Values;

        /// <summary>A region by its ID, or null.</summary>
        public FocusRegion? Region(string id) => _regions.TryGetValue(id, out var region) ? region : null;

        /// <summary>The ID of the region that is the part <paramref name="name"/>, or null.</summary>
        public string? Named(string name)
        {
            foreach (var region in _regions.Values)
                if (region.Name == name) return region.Id;
            return null;
        }

        /// <summary>How many places a region has, at least one.</summary>
        public int Places(string id) => _places == null ? 1 : Math.Max(1, _places(id));

        /// <summary>Whether a move can go to this target now: the region is here, is showing, and the move's <c>when</c> holds.</summary>
        public bool Takes(MoveTarget target) =>
            _regions.ContainsKey(target.Id) && (_showing == null || _showing(target.Id)) && (target.When == null || _holds == null || _holds(target.When));
    }

    /// <summary>
    /// The launcher's one cursor (docs/layout-renderer.md, section 7): the frame's regions and the showing screen's are
    /// one set, and the cursor is on one of them. Free of XAML; the shell owns one and tells it which screen is showing,
    /// and asks it where a move goes. Inside a region nothing is the manager's: a region handles the controller along its
    /// own axis itself and asks the manager only when it can't use a press. The manager answers from the named moves:
    /// <list type="bullet">
    /// <item>From a screen's region, the move as the screen names it: the first target that is showing and whose
    /// <c>when</c> holds. When the screen names none (or none of its targets can be taken), the same move is tried out of
    /// the frame's content region, where the screen sits (Up from Home's buttons goes to the header that way).</item>
    /// <item>From a frame's region, the frame's move; a move to the content lands in the showing screen, where the
    /// screen's <c>focus.enter</c> says for that move, otherwise on the region it starts on.</item>
    /// <item>A move that names nothing the cursor can take leaves it where it is.</item>
    /// </list>
    /// Landing on a region by Left puts the cursor on its last place (Options, coming to the hero's buttons from the
    /// panel), any other move on its first. Nothing here runs per frame: a press is a few dictionary lookups and the
    /// screen's own answers, with nothing allocated.
    /// </summary>
    internal sealed class FocusManager
    {
        public const string Up = "up", Down = "down", Left = "left", Right = "right", Back = "back";

        private string? _content;

        public FocusManager(FocusGraph frame)
        {
            Frame = frame;
            _content = frame.Named(ShellLayout.Content);
        }

        /// <summary>The frame's regions: the header's buttons and the content, where the showing screen is.</summary>
        public FocusGraph Frame { get; private set; }

        /// <summary>The showing screen's regions; null until the shell shows its first tab.</summary>
        public FocusGraph? Screen { get; private set; }

        public FocusSpot Cursor { get; private set; }

        /// <summary>Where the showing screen starts, or null with no screen.</summary>
        public FocusSpot? Start => Screen?.Start is string start ? new FocusSpot(false, start) : null;

        /// <summary>The cursor is on this region of the showing screen.</summary>
        public bool On(string region) => !Cursor.InFrame && Cursor.Region == region;

        /// <summary>Puts the cursor on a spot. What else a move does (the rings, the footer, the sound) is the shell's.</summary>
        public void Put(FocusSpot spot) => Cursor = spot;

        /// <summary>
        /// A tab is shown: its regions are the screen's now, and the cursor goes to where it starts, except that when the
        /// same screen is shown again with the cursor on <paramref name="keep"/> (its search bar) it stays there.
        /// </summary>
        public void Show(FocusGraph screen, string? keep = null)
        {
            bool stay = keep != null && ReferenceEquals(screen, Screen) && On(keep);
            Screen = screen;
            if (!stay && Start is { } start) Cursor = start;
        }

        /// <summary>The showing screen was drawn again from another layout: its regions change, the cursor isn't moved.</summary>
        public void Redraw(FocusGraph screen) => Screen = screen;

        /// <summary>
        /// The frame was drawn again from another layout (a development switch): its regions change. A cursor on the
        /// frame stays on the region with the same ID when the new frame has it showing, otherwise it goes to where the
        /// showing screen starts; a cursor on the screen isn't moved.
        /// </summary>
        public void Reframe(FocusGraph frame)
        {
            Frame = frame;
            _content = frame.Named(ShellLayout.Content);
            if (Cursor.InFrame && !frame.Takes(new MoveTarget(Cursor.Region)) && Start is { } start) Cursor = start;
        }

        /// <summary>Where <paramref name="move"/> takes the cursor from where it is, or null when it stays.</summary>
        public FocusSpot? Find(string move) => Find(Cursor, move);

        /// <summary>Where <paramref name="move"/> takes the cursor from <paramref name="from"/>, or null when it stays.</summary>
        public FocusSpot? Find(FocusSpot from, string move)
        {
            if (!from.InFrame && Screen != null && Screen.Region(from.Region) is { } region
                && region.Moves.TryGetValue(move, out var named) && First(Screen, named) is string target)
                return new FocusSpot(false, target, Land(Screen, target, move));

            // A move the screen doesn't name goes on as the same move out of the frame's content, where the screen is.
            string? frameFrom = from.InFrame ? from.Region : _content;
            if (frameFrom == null || Frame.Region(frameFrom) is not { } frameRegion || !frameRegion.Moves.TryGetValue(move, out var targets))
                return null;
            for (int i = 0; i < targets.Count; i++)
            {
                var next = targets[i];
                if (next.Id == _content)
                {
                    // Into the content: the showing screen. From the content itself that would go nowhere.
                    if (from.InFrame) return Enter(move);
                    continue;
                }
                if (Frame.Takes(next)) return new FocusSpot(true, next.Id, Land(Frame, next.Id, move));
            }
            return null;
        }

        /// <summary>Where a move from the frame lands in the showing screen: its entry for that move, otherwise its start.</summary>
        public FocusSpot? Enter(string move)
        {
            if (Screen == null) return null;
            if (Screen.Enter.TryGetValue(move, out var targets) && First(Screen, targets) is string target)
                return new FocusSpot(false, target, Land(Screen, target, move));
            return Start;
        }

        /// <summary>The named move a button makes when its region can't use it: a direction, or <c>back</c> for B; null for any other.</summary>
        public static string? MoveOf(PadButton button) => button switch
        {
            PadButton.Up => Up,
            PadButton.Down => Down,
            PadButton.Left => Left,
            PadButton.Right => Right,
            PadButton.B => Back,
            _ => null,
        };

        private static string? First(FocusGraph graph, IReadOnlyList<MoveTarget> targets)
        {
            for (int i = 0; i < targets.Count; i++)
                if (graph.Takes(targets[i])) return targets[i].Id;
            return null;
        }

        /// <summary>The place the cursor lands on in a region: its last coming in by Left (from its right), otherwise its first.</summary>
        private static int Land(FocusGraph graph, string region, string move) => move == Left ? graph.Places(region) - 1 : 0;
    }
}
