using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// Builds a resolved layout (<see cref="LayoutPlan"/>) out of XAML elements, once, when a surface is built. Layers
    /// and grids become <see cref="Grid"/>s, stacks <see cref="StackPanel"/>s and spacers empty <see cref="Border"/>s;
    /// a part is the surface's own element, moved out of wherever the XAML declared it; a carousel is the element the
    /// surface supplies for it. Only the properties a node names are set, so everything else keeps WinUI's defaults
    /// (or the part's own XAML). Nothing here runs again after the build: no frame or button press looks at the layout.
    /// </summary>
    internal static class LayoutRenderer
    {
        /// <summary>
        /// Draws <paramref name="plan"/> into <paramref name="host"/>, replacing what the host held. The root, when it is
        /// a layer or a grid with no placement of its own, is the host itself; anything else is placed in it. Returns the
        /// elements by node ID, or null when something couldn't be drawn (each reason is added to
        /// <paramref name="problems"/>); the parts are then left wherever they ended up, for a second plan to place.
        /// </summary>
        public static Dictionary<string, FrameworkElement>? Render(LayoutPlan plan, Grid host, IReadOnlyDictionary<string, FrameworkElement> parts,
            Func<PlanNode, FrameworkElement?> smart, List<LayoutProblem> problems)
        {
            int before = problems.Count(p => p.IsError);
            var byId = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
            var used = new HashSet<FrameworkElement>(ReferenceEqualityComparer.Instance);
            foreach (var part in parts.Values) Detach(part);

            var root = plan.Root;
            bool intoHost = root.Type is "layer" or "grid" && root.Placement == PlanPlacement.None;
            host.Children.Clear();
            if (intoHost)
            {
                if (root.Id != null) byId[root.Id] = host;
                // A plan drawn before this one may have given the host rows or columns.
                host.RowDefinitions.Clear();
                host.ColumnDefinitions.Clear();
                ApplyGrid(host, root);
                foreach (var child in root.Children)
                    if (Build(child, plan.File, parts, smart, byId, used, problems) is { } element) host.Children.Add(element);
            }
            else if (Build(root, plan.File, parts, smart, byId, used, problems) is { } element)
            {
                host.Children.Add(element);
            }
            return problems.Count(p => p.IsError) > before ? null : byId;
        }

        private static FrameworkElement? Build(PlanNode node, string file, IReadOnlyDictionary<string, FrameworkElement> parts,
            Func<PlanNode, FrameworkElement?> smart, Dictionary<string, FrameworkElement> byId, HashSet<FrameworkElement> used, List<LayoutProblem> problems)
        {
            FrameworkElement? element;
            switch (node.Type)
            {
                case "layer":
                    element = new Grid();
                    break;
                case "grid":
                    var grid = new Grid();
                    ApplyGrid(grid, node);
                    element = grid;
                    break;
                case "stack":
                    var stack = new StackPanel();
                    if (node.Orientation is PlanOrientation orientation)
                        stack.Orientation = orientation == PlanOrientation.Horizontal ? Orientation.Horizontal : Orientation.Vertical;
                    if (node.Spacing is double spacing) stack.Spacing = spacing;
                    element = stack;
                    break;
                case "spacer":
                    element = new Border();
                    break;
                case "part":
                    element = node.Name != null && parts.TryGetValue(node.Name, out var part) ? part : null;
                    if (element == null)
                        problems.Add(LayoutProblem.Error(file, node.Path + ".name", $"This surface has no element for the part \"{node.Name}\"."));
                    break;
                case "carousel":
                    element = smart(node);
                    if (element == null)
                        problems.Add(LayoutProblem.Error(file, node.Path + ".type", "This surface has no row to draw the carousel with."));
                    else
                        Detach(element);
                    break;
                default:
                    problems.Add(LayoutProblem.Error(file, node.Path + ".type", $"Scarlett doesn't draw a \"{node.Type}\" yet."));
                    return null;
            }
            if (element == null) return null;
            if (!used.Add(element))
            {
                problems.Add(LayoutProblem.Error(file, node.Path, "This element is already placed elsewhere in the layout; an element can be placed once."));
                return null;
            }

            if (node.Id != null) byId[node.Id] = element;
            Place(element, node.Placement);
            if (element is Panel panel && node.Type is "layer" or "grid" or "stack")
                foreach (var child in node.Children)
                    if (Build(child, file, parts, smart, byId, used, problems) is { } built) panel.Children.Add(built);
            return element;
        }

        /// <summary>Sets a grid's rows, columns and spacings, each only when the node gives it.</summary>
        private static void ApplyGrid(Grid grid, PlanNode node)
        {
            if (node.Rows != null)
                foreach (var length in node.Rows) grid.RowDefinitions.Add(new RowDefinition { Height = Length(length) });
            if (node.Columns != null)
                foreach (var length in node.Columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Length(length) });
            if (node.RowSpacing is double rowSpacing) grid.RowSpacing = rowSpacing;
            if (node.ColumnSpacing is double columnSpacing) grid.ColumnSpacing = columnSpacing;
        }

        private static GridLength Length(PlanLength length) => length.Kind switch
        {
            PlanLengthKind.Auto => GridLength.Auto,
            PlanLengthKind.Star => new GridLength(length.Value, GridUnitType.Star),
            _ => new GridLength(length.Value, GridUnitType.Pixel),
        };

        /// <summary>Sets an element's place in its parent, each property only when the plan gives it.</summary>
        private static void Place(FrameworkElement element, PlanPlacement p)
        {
            if (p.Row is int row) Grid.SetRow(element, row);
            if (p.Column is int column) Grid.SetColumn(element, column);
            if (p.RowSpan is int rowSpan) Grid.SetRowSpan(element, rowSpan);
            if (p.ColumnSpan is int columnSpan) Grid.SetColumnSpan(element, columnSpan);
            if (p.AlignX is PlanAlignX x)
                element.HorizontalAlignment = x switch
                {
                    PlanAlignX.Left => HorizontalAlignment.Left,
                    PlanAlignX.Center => HorizontalAlignment.Center,
                    PlanAlignX.Right => HorizontalAlignment.Right,
                    _ => HorizontalAlignment.Stretch,
                };
            if (p.AlignY is PlanAlignY y)
                element.VerticalAlignment = y switch
                {
                    PlanAlignY.Top => VerticalAlignment.Top,
                    PlanAlignY.Center => VerticalAlignment.Center,
                    PlanAlignY.Bottom => VerticalAlignment.Bottom,
                    _ => VerticalAlignment.Stretch,
                };
            if (p.Margin is PlanThickness m) element.Margin = new Thickness(m.Left, m.Top, m.Right, m.Bottom);
            if (p.Width is double width) element.Width = width;
            if (p.Height is double height) element.Height = height;
            if (p.MinWidth is double minWidth) element.MinWidth = minWidth;
            if (p.MaxWidth is double maxWidth) element.MaxWidth = maxWidth;
            if (p.MinHeight is double minHeight) element.MinHeight = minHeight;
            if (p.MaxHeight is double maxHeight) element.MaxHeight = maxHeight;
        }

        /// <summary>Takes an element out of the panel or border it is in, so it can be placed again.</summary>
        private static void Detach(FrameworkElement element)
        {
            switch (element.Parent)
            {
                case Panel panel: panel.Children.Remove(element); break;
                case Border border when border.Child == element: border.Child = null; break;
            }
        }
    }
}
