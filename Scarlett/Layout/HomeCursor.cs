using Scarlett.Services;
using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>Which of the shell's cursor zones a region of Home's layout stands for, until the focus manager replaces them.</summary>
    internal enum HomeZone { Content, Hero, Strip }

    /// <summary>What a press that the region couldn't use itself does with the cursor.</summary>
    internal enum CursorStepKind { Stay, Region, Header }

    /// <summary>Where the cursor goes after a press: it stays, goes to a region (by its ID), or leaves Home for the header.</summary>
    internal readonly record struct CursorStep(CursorStepKind Kind, string? Region = null)
    {
        public static readonly CursorStep Stay = new(CursorStepKind.Stay);
        public static readonly CursorStep Header = new(CursorStepKind.Header);

        public static CursorStep To(string region) => new(CursorStepKind.Region, region);

        public override string ToString() => Kind == CursorStepKind.Region ? Region! : Kind.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// The cursor on Home when Home is drawn from a layout: which region stands for which of the shell's zones, which
    /// presses a region runs along its own axis, and where a press it can't use goes by the layout's named moves. Free of
    /// XAML, so the tests walk a layout with it. Home uses it only for a layout other than Scarlett Default's in this step;
    /// Scarlett Default's cursor still moves by Home's own code and ShellPage.Focus.cs (the tests hold the two to the same
    /// moves, which is what step 4's focus manager builds on).
    /// </summary>
    internal sealed class HomeCursor
    {
        private readonly Dictionary<string, PlanRegion> _byId = new(StringComparer.Ordinal);
        private readonly Dictionary<PlanRegion, PlanOrientation> _axes = new(ReferenceEqualityComparer.Instance);

        public HomeCursor(LayoutPlan plan)
        {
            Plan = plan;
            var nodes = new Dictionary<string, PlanNode>(StringComparer.Ordinal);
            foreach (var node in plan.Root.DescendantsAndSelf()) nodes.TryAdd(node.Path, node);
            foreach (var region in plan.Regions)
            {
                if (region.Id != null) _byId.TryAdd(region.Id, region);
                var node = nodes.GetValueOrDefault(region.Path);
                switch (region.Type)
                {
                    case "carousel" or "list" when Main == null && node != null && HomeLayout.IsGames(node):
                        Main = region;
                        // A list runs down unless it says otherwise; the carousel, Home's row, runs across.
                        _axes[region] = region.Type == "list" && node.Orientation != PlanOrientation.Horizontal
                            ? PlanOrientation.Vertical : PlanOrientation.Horizontal;
                        break;
                    case "part" when region.Name == HomeLayout.Buttons:
                        Buttons ??= region;
                        break;
                    case "part" when region.Name == HomeLayout.Strip:
                        Strip ??= region;
                        _axes[region] = PlanOrientation.Horizontal;
                        break;
                    case "part" when region.Name == HomeLayout.Dock:
                        Dock ??= region;
                        _axes[region] = PlanOrientation.Vertical;
                        break;
                }
            }
        }

        public LayoutPlan Plan { get; }

        /// <summary>The layout's main region: its list of games, or the carousel (the shell's content zone).</summary>
        public PlanRegion? Main { get; }

        /// <summary>The hero's buttons (the shell's hero zone).</summary>
        public PlanRegion? Buttons { get; }

        /// <summary>Quick Resume's strip and its panel (the shell's strip zone; the one Home's setting picks shows).</summary>
        public PlanRegion? Strip { get; }
        public PlanRegion? Dock { get; }

        /// <summary>The region the layout starts on: its <c>focus.start</c>, otherwise the main region.</summary>
        public PlanRegion? Start => (Plan.FocusStart != null ? Region(Plan.FocusStart) : null) ?? Main;

        /// <summary>A region by its ID, or null.</summary>
        public PlanRegion? Region(string id) => _byId.TryGetValue(id, out var region) ? region : null;

        /// <summary>The shell's zone a region stands for, or null for a region the shell has no zone for yet.</summary>
        public HomeZone? ZoneOf(PlanRegion region) =>
            ReferenceEquals(region, Main) ? HomeZone.Content
            : ReferenceEquals(region, Buttons) ? HomeZone.Hero
            : ReferenceEquals(region, Strip) || ReferenceEquals(region, Dock) ? HomeZone.Strip
            : null;

        /// <summary>The region standing for a zone; for the strip zone, the panel when Quick Resume is in the panel.</summary>
        public PlanRegion? For(HomeZone zone, bool dock) => zone switch
        {
            HomeZone.Content => Main,
            HomeZone.Hero => Buttons,
            _ => dock ? Dock : Strip,
        };

        /// <summary>
        /// The step a region runs itself for a direction along its axis: <c>previous</c> or <c>next</c> (Up / Down on a
        /// list running down, Left / Right on the row and the strip), or null when the direction isn't along it. The
        /// hero's buttons have none here: Home moves between Play and Options itself.
        /// </summary>
        public string? Inside(PlanRegion region, PadButton button)
        {
            if (!_axes.TryGetValue(region, out var axis)) return null;
            return (axis, button) switch
            {
                (PlanOrientation.Vertical, PadButton.Up) or (PlanOrientation.Horizontal, PadButton.Left) => "previous",
                (PlanOrientation.Vertical, PadButton.Down) or (PlanOrientation.Horizontal, PadButton.Right) => "next",
                _ => null,
            };
        }

        /// <summary>
        /// Where the cursor goes after <paramref name="button"/> on <paramref name="from"/>. When the region moved inside
        /// itself (<paramref name="moved"/>: the model answered that the step did something) it stays; otherwise it goes
        /// to the first target of the layout's named move that <paramref name="showing"/> says is on screen. Up with no
        /// such target leaves Home for the shell's header, as the header isn't in Home's layout; any other direction stays.
        /// </summary>
        public static CursorStep Step(PlanRegion from, PadButton button, bool moved, Func<string, bool> showing)
        {
            if (moved) return CursorStep.Stay;
            string? direction = Direction(button);
            if (direction == null) return CursorStep.Stay;
            if (from.Moves.TryGetValue(direction, out var targets))
                foreach (var id in targets)
                    if (showing(id)) return CursorStep.To(id);
            return button == PadButton.Up ? CursorStep.Header : CursorStep.Stay;
        }

        /// <summary>The named move's direction for a press, or null for a press that isn't a direction.</summary>
        public static string? Direction(PadButton button) => button switch
        {
            PadButton.Up => "up",
            PadButton.Down => "down",
            PadButton.Left => "left",
            PadButton.Right => "right",
            _ => null,
        };
    }
}
