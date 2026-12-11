using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>
    /// Which of a Home layout's regions Home's code drives: its games (the row or a list on <c>home.games</c>), the
    /// hero's buttons, and Quick Resume's strip and panel, by their IDs; and which presses a region runs along its own
    /// axis. Free of XAML, so the tests walk a layout with it. Where a press a region can't use goes is the layout's
    /// named moves, through the focus manager.
    /// </summary>
    internal sealed class HomeRegions
    {
        private readonly Dictionary<string, PlanOrientation> _axes = new(StringComparer.Ordinal);

        public HomeRegions(LayoutPlan plan)
        {
            var nodes = new Dictionary<string, PlanNode>(StringComparer.Ordinal);
            foreach (var node in plan.Root.DescendantsAndSelf()) nodes.TryAdd(node.Path, node);
            foreach (var region in plan.Regions)
            {
                if (region.Id is not string id) continue;
                var node = nodes.GetValueOrDefault(region.Path);
                switch (region.Type)
                {
                    case "carousel" or "list" when Main == null && node != null && HomeLayout.IsGames(node):
                        Main = id;
                        // A list runs down unless it says otherwise; the carousel, Home's row, runs across.
                        _axes[id] = region.Type == "list" && node.Orientation != PlanOrientation.Horizontal
                            ? PlanOrientation.Vertical : PlanOrientation.Horizontal;
                        break;
                    case "part" when region.Name == HomeLayout.Buttons:
                        Buttons ??= id;
                        break;
                    case "part" when region.Name == HomeLayout.Strip:
                        Strip ??= id;
                        _axes[id] = PlanOrientation.Horizontal;
                        break;
                    // Quick Resume's games drawn by the layout itself, in a carousel across or a list: Home drives it as
                    // the strip, with its own Quick Resume actions.
                    case "carousel" or "list" when Strip == null && node != null && node.Binds.GetValueOrDefault("items") == HomeViewModel.QuickResumeFeed:
                        Strip = id;
                        _axes[id] = region.Type == "list" && node.Orientation != PlanOrientation.Horizontal
                            ? PlanOrientation.Vertical : PlanOrientation.Horizontal;
                        break;
                    case "part" when region.Name == HomeLayout.Dock:
                        Dock ??= id;
                        _axes[id] = PlanOrientation.Vertical;
                        break;
                }
                // Any other list or carousel the layout draws steps along its own axis through its bound actions too.
                if (region.Type is "list" or "carousel" && node != null && !_axes.ContainsKey(id))
                    _axes[id] = region.Type == "list" && node.Orientation != PlanOrientation.Horizontal
                        ? PlanOrientation.Vertical : PlanOrientation.Horizontal;
            }
        }

        /// <summary>The games: Home's row, or a layout's list of them.</summary>
        public string? Main { get; }

        /// <summary>The hero's buttons: Play (or Resume, Return to game) at place 0, Options at 1.</summary>
        public string? Buttons { get; }

        /// <summary>
        /// Quick Resume's strip above the row (or a carousel or list of its games the layout draws instead), and its
        /// panel at the right; Home's setting picks which shows.
        /// </summary>
        public string? Strip { get; }
        public string? Dock { get; }

        /// <summary>The region is Quick Resume's strip or its panel.</summary>
        public bool IsQuickResume(string? region) => region != null && (region == Strip || region == Dock);

        /// <summary>
        /// The step a region runs itself for a direction along its axis: <c>previous</c> or <c>next</c> (Up / Down on a
        /// list running down and on the panel, Left / Right on the row, the strip and any carousel), or null when the
        /// direction isn't along it. The hero's buttons and a layout's buttons have none here: Home moves between Play and
        /// Options itself.
        /// </summary>
        public string? Inside(string region, PadButton button)
        {
            if (!_axes.TryGetValue(region, out var axis)) return null;
            return (axis, button) switch
            {
                (PlanOrientation.Vertical, PadButton.Up) or (PlanOrientation.Horizontal, PadButton.Left) => "previous",
                (PlanOrientation.Vertical, PadButton.Down) or (PlanOrientation.Horizontal, PadButton.Right) => "next",
                _ => null,
            };
        }
    }
}
