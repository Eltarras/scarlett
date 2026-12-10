using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Layout
{
    /// <summary>Where a node sits across its parent's slot. Left out of a plan, the element keeps its own default (stretch).</summary>
    internal enum PlanAlignX { Left, Center, Right, Stretch }

    /// <summary>Where a node sits down its parent's slot. Left out of a plan, the element keeps its own default (stretch).</summary>
    internal enum PlanAlignY { Top, Center, Bottom, Stretch }

    internal enum PlanOrientation { Vertical, Horizontal }

    /// <summary>A margin in pixels: left, top, right, bottom.</summary>
    internal readonly record struct PlanThickness(double Left, double Top, double Right, double Bottom);

    internal enum PlanLengthKind { Auto, Star, Pixels }

    /// <summary>A grid row's or column's length: <c>auto</c>, a share of what is left (<c>*</c>, <c>2*</c>) or pixels.</summary>
    internal readonly record struct PlanLength(PlanLengthKind Kind, double Value);

    /// <summary>
    /// A node's place in its parent with every value resolved to a number or an alignment. A null field wasn't written,
    /// so the renderer leaves that property at the element's own value.
    /// </summary>
    internal sealed record PlanPlacement
    {
        public static readonly PlanPlacement None = new();

        public int? Row { get; init; }
        public int? Column { get; init; }
        public int? RowSpan { get; init; }
        public int? ColumnSpan { get; init; }
        public PlanAlignX? AlignX { get; init; }
        public PlanAlignY? AlignY { get; init; }
        public PlanThickness? Margin { get; init; }
        public double? Width { get; init; }
        public double? Height { get; init; }
        public double? MinWidth { get; init; }
        public double? MaxWidth { get; init; }
        public double? MinHeight { get; init; }
        public double? MaxHeight { get; init; }
    }

    /// <summary>
    /// One node of a resolved layout: its type, its ID, the part it places (by name), its place in its parent and its own
    /// values (a stack's orientation and spacing, a grid's rows, columns and spacings), all as numbers. A carousel's
    /// bindings aren't kept: for now it is always its surface's own row, which the surface supplies.
    /// </summary>
    internal sealed record PlanNode(string Type, string Path)
    {
        public string? Id { get; init; }
        public string? Name { get; init; }
        public PlanPlacement Placement { get; init; } = PlanPlacement.None;
        public PlanOrientation? Orientation { get; init; }
        public double? Spacing { get; init; }
        public IReadOnlyList<PlanLength>? Rows { get; init; }
        public IReadOnlyList<PlanLength>? Columns { get; init; }
        public double? RowSpacing { get; init; }
        public double? ColumnSpacing { get; init; }
        public IReadOnlyList<PlanNode> Children { get; init; } = Array.Empty<PlanNode>();

        /// <summary>This node and every node under it, parents before their children.</summary>
        public IEnumerable<PlanNode> DescendantsAndSelf()
        {
            yield return this;
            foreach (var child in Children)
                foreach (var node in child.DescendantsAndSelf()) yield return node;
        }
    }

    /// <summary>A variant of a surface's layout resolved for drawing: the file it came from and its tree.</summary>
    internal sealed record LayoutPlan(string File, string Surface, string Variant, PlanNode Root)
    {
        /// <summary>The node with this ID, or null.</summary>
        public PlanNode? Find(string id) => Root.DescendantsAndSelf().FirstOrDefault(n => n.Id == id);
    }

    /// <summary>
    /// Turns a validated variant of a layout into a <see cref="LayoutPlan"/>: every length, margin and alignment as a
    /// number or an enum, so the XAML renderer only applies values and the tests can hold a layout to exact numbers.
    /// It handles what the renderer draws so far: <c>layer</c>, <c>stack</c>, <c>grid</c>, <c>spacer</c>, <c>part</c>
    /// and <c>carousel</c>, with their placement. Anything else (another node type, a <c>when</c>, a token where a
    /// number goes) is reported as an error with the file and path, never skipped silently. Named moves and
    /// <c>focus.start</c> are checked by the validator only: the cursor still moves by the screens' own code.
    /// </summary>
    internal static class LayoutResolver
    {
        /// <summary>The node types the renderer draws so far.</summary>
        public static readonly IReadOnlyList<string> Drawn = new[] { "layer", "stack", "grid", "spacer", "part", "carousel" };

        private static readonly Regex StarLength = new(@"^([0-9]+(\.[0-9]+)?)?\*$", RegexOptions.CultureInvariant);

        /// <summary>Resolves one variant; null when the file has no such variant. Problems are added to <paramref name="problems"/>.</summary>
        public static LayoutPlan? Resolve(LayoutFile layout, string variant, List<LayoutProblem> problems)
        {
            if (!layout.Variants.TryGetValue(variant, out var root))
            {
                problems.Add(LayoutProblem.Error(layout.File, "$.variants", $"The layout has no \"{variant}\" variant."));
                return null;
            }
            var parts = new Dictionary<string, string>(StringComparer.Ordinal);
            var plan = new LayoutPlan(layout.File, layout.Surface, variant, Node(root, null, parts, problems));
            return plan;
        }

        private static PlanNode Node(LayoutNode node, string? parentType, Dictionary<string, string> parts, List<LayoutProblem> problems)
        {
            void Error(string path, string message) => problems.Add(LayoutProblem.Error(node.File, path, message));

            if (!Drawn.Contains(node.Type, StringComparer.Ordinal))
                Error(node.Path + ".type", $"Scarlett doesn't draw a \"{node.Type}\" yet. The node types drawn so far are {List(Drawn)}.");
            if (node.When != null)
                Error(node.When.Path, "\"when\" isn't drawn yet, so the node would always show. Leave it out for now; the parts show and hide themselves.");
            if (node.Type == "part" && node.Name != null)
            {
                if (parts.TryGetValue(node.Name, out var first))
                    Error(node.Path + ".name", $"\"{node.Name}\" is already placed at {first}. A part is one element, so it can be placed once.");
                else
                    parts[node.Name] = node.Path;
            }

            var result = new PlanNode(node.Type, node.Path)
            {
                Id = node.Id,
                Name = node.Name,
                Placement = Placement(node, parentType, Error),
            };
            switch (node.Type)
            {
                case "stack":
                    result = result with
                    {
                        Orientation = node.Text("orientation") switch
                        {
                            "horizontal" => PlanOrientation.Horizontal,
                            "vertical" => PlanOrientation.Vertical,
                            _ => null,
                        },
                        Spacing = Number(node, "spacing", Error),
                    };
                    break;
                case "grid":
                    result = result with
                    {
                        Rows = Lengths(node, "rows", Error),
                        Columns = Lengths(node, "columns", Error),
                        RowSpacing = Number(node, "rowSpacing", Error),
                        ColumnSpacing = Number(node, "columnSpacing", Error),
                    };
                    break;
            }
            return result with { Children = node.Children.Select(c => Node(c, node.Type, parts, problems)).ToList() };
        }

        private static PlanPlacement Placement(LayoutNode node, string? parentType, Action<string, string> error)
        {
            var p = node.Placement;
            if ((p.Row ?? p.Column ?? p.RowSpan ?? p.ColumnSpan) != null && parentType != "grid")
                error(node.Path, "\"row\", \"column\", \"rowSpan\" and \"columnSpan\" place a node in a grid, and this node's parent isn't one. Leave them out.");

            PlanAlignX? x = null;
            PlanAlignY? y = null;
            if (p.Align != null)
            {
                x = p.Align switch
                {
                    "topLeft" or "left" or "bottomLeft" => PlanAlignX.Left,
                    "top" or "center" or "bottom" => PlanAlignX.Center,
                    "topRight" or "right" or "bottomRight" => PlanAlignX.Right,
                    "stretch" => PlanAlignX.Stretch,
                    _ => null,
                };
                y = p.Align switch
                {
                    "topLeft" or "top" or "topRight" => PlanAlignY.Top,
                    "left" or "center" or "right" => PlanAlignY.Center,
                    "bottomLeft" or "bottom" or "bottomRight" => PlanAlignY.Bottom,
                    "stretch" => PlanAlignY.Stretch,
                    _ => null,
                };
            }
            if (p.AlignX != null)
                x = p.AlignX switch { "left" => PlanAlignX.Left, "center" => PlanAlignX.Center, "right" => PlanAlignX.Right, "stretch" => PlanAlignX.Stretch, _ => null };
            if (p.AlignY != null)
                y = p.AlignY switch { "top" => PlanAlignY.Top, "center" => PlanAlignY.Center, "bottom" => PlanAlignY.Bottom, "stretch" => PlanAlignY.Stretch, _ => null };

            return new PlanPlacement
            {
                Row = p.Row,
                Column = p.Column,
                RowSpan = p.RowSpan,
                ColumnSpan = p.ColumnSpan,
                AlignX = x,
                AlignY = y,
                Margin = p.Margin != null ? Thickness(p.Margin, node.Path + "." + LayoutNode.MarginKey, error) : null,
                Width = Size(p.Width, node.Path + ".width", error),
                Height = Size(p.Height, node.Path + ".height", error),
                MinWidth = Size(p.MinWidth, node.Path + ".minWidth", error),
                MaxWidth = Size(p.MaxWidth, node.Path + ".maxWidth", error),
                MinHeight = Size(p.MinHeight, node.Path + ".minHeight", error),
                MaxHeight = Size(p.MaxHeight, node.Path + ".maxHeight", error),
            };
        }

        // ── Values ───────────────────────────────────────────────────────────

        private static double? Number(LayoutNode node, string property, Action<string, string> error) =>
            node.Properties.TryGetValue(property, out var value) ? Size(value, node.Path + "." + property, error) : null;

        /// <summary>A size or spacing in pixels. Token values aren't applied from a package yet, so a token is reported.</summary>
        private static double? Size(LayoutValue? value, string path, Action<string, string> error)
        {
            if (value == null) return null;
            if (value.IsNumber && value.Number >= 0) return value.Number;
            error(path, value.IsString
                ? $"Token values aren't applied to layouts yet, so \"{value.Text}\" can't be used here for now. Write the number in pixels."
                : $"This must be a number of pixels, not {value.Describe()}.");
            return null;
        }

        private static PlanThickness? Thickness(LayoutValue value, string path, Action<string, string> error)
        {
            if (value.Kind != ValueKind.Array)
                return Size(value, path, error) is double all ? new PlanThickness(all, all, all, all) : null;
            var sides = new double[value.Items.Count];
            for (int i = 0; i < sides.Length; i++)
            {
                if (Size(value.Items[i], $"{path}[{i}]", error) is not double side) return null;
                sides[i] = side;
            }
            switch (sides.Length)
            {
                case 2: return new PlanThickness(sides[0], sides[1], sides[0], sides[1]);
                case 4: return new PlanThickness(sides[0], sides[1], sides[2], sides[3]);
                default:
                    error(path, "A margin is one value, or a list of two (sides, then top and bottom) or four (left, top, right, bottom).");
                    return null;
            }
        }

        private static IReadOnlyList<PlanLength>? Lengths(LayoutNode node, string property, Action<string, string> error)
        {
            if (!node.Properties.TryGetValue(property, out var value)) return null;
            string path = node.Path + "." + property;
            if (value.Kind != ValueKind.Array)
            {
                error(path, $"This is a list of lengths, such as [\"*\", \"auto\"], not {value.Describe()}.");
                return null;
            }
            var lengths = new List<PlanLength>();
            for (int i = 0; i < value.Items.Count; i++)
            {
                var item = value.Items[i];
                if (item.IsString && item.Text == "auto") lengths.Add(new PlanLength(PlanLengthKind.Auto, 1));
                else if (item.IsString && StarLength.IsMatch(item.Text!))
                    lengths.Add(new PlanLength(PlanLengthKind.Star, item.Text!.Length == 1
                        ? 1
                        : double.Parse(item.Text![..^1], System.Globalization.CultureInfo.InvariantCulture)));
                else if (Size(item, $"{path}[{i}]", error) is double pixels) lengths.Add(new PlanLength(PlanLengthKind.Pixels, pixels));
                else return null;
            }
            return lengths;
        }

        private static string List(IEnumerable<string> names) => string.Join(", ", names.Select(n => "\"" + n + "\""));
    }
}
