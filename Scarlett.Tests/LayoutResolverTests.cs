using Scarlett.Layout;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LayoutResolverTests
    {
        private const string File = "layouts/test.json";

        /// <summary>Parses a Home layout whose default variant is <paramref name="variant"/> and resolves it.</summary>
        private static (LayoutPlan? Plan, List<LayoutProblem> Problems) Resolve(string variant)
        {
            var parsed = new List<LayoutProblem>();
            var layout = LayoutParser.ParseLayout(File, $$"""{ "surface": "home", "variants": { "default": {{variant}} } }""", parsed);
            Assert.Empty(parsed);
            var problems = new List<LayoutProblem>();
            return (LayoutResolver.Resolve(layout!, LayoutFile.DefaultVariant, problems), problems);
        }

        private static void AssertOnlyError(List<LayoutProblem> problems, string path)
        {
            Assert.True(problems.Count > 0, "Expected a problem at " + path);
            Assert.All(problems, p =>
            {
                Assert.True(p.IsError, p.ToString());
                Assert.Equal(File, p.File);
                Assert.Equal(path, p.Path);
            });
        }

        [Fact]
        public void PlacementAndValuesAreResolvedToNumbers()
        {
            var (plan, problems) = Resolve("""
                { "type": "grid", "rows": ["*", "auto", 40, "2*"], "columns": ["auto"], "rowSpacing": 4, "columnSpacing": 6, "children": [
                  { "type": "stack", "orientation": "horizontal", "spacing": 10, "row": 1, "column": 0, "rowSpan": 2, "columnSpan": 1,
                    "align": "bottomRight", "margin": [1, 2, 3, 4], "width": 10, "height": 20, "minWidth": 1, "maxWidth": 100,
                    "minHeight": 2, "maxHeight": 200 },
                  { "type": "spacer", "row": 3, "alignX": "center", "margin": [8, 2] },
                  { "type": "spacer", "row": 3, "alignY": "stretch", "margin": 5 },
                  { "type": "layer", "row": 0, "align": "top" } ] }
                """);

            Assert.Empty(problems);
            var root = plan!.Root;
            Assert.Equal(new[] { new PlanLength(PlanLengthKind.Star, 1), new PlanLength(PlanLengthKind.Auto, 1), new PlanLength(PlanLengthKind.Pixels, 40),
                new PlanLength(PlanLengthKind.Star, 2) }, root.Rows);
            Assert.Equal(new[] { new PlanLength(PlanLengthKind.Auto, 1) }, root.Columns);
            Assert.Equal(4.0, root.RowSpacing!.Value);
            Assert.Equal(6.0, root.ColumnSpacing!.Value);

            var stack = root.Children[0];
            Assert.Equal(PlanOrientation.Horizontal, stack.Orientation);
            Assert.Equal(10.0, stack.Spacing!.Value);
            Assert.Equal(new PlanPlacement
            {
                Row = 1, Column = 0, RowSpan = 2, ColumnSpan = 1, AlignX = PlanAlignX.Right, AlignY = PlanAlignY.Bottom,
                Margin = new PlanThickness(1, 2, 3, 4), Width = 10, Height = 20, MinWidth = 1, MaxWidth = 100, MinHeight = 2, MaxHeight = 200,
            }, stack.Placement);

            // One axis only: the other is left to the element's own default.
            Assert.Equal(new PlanPlacement { Row = 3, AlignX = PlanAlignX.Center, Margin = new PlanThickness(8, 2, 8, 2) }, root.Children[1].Placement);
            Assert.Equal(new PlanPlacement { Row = 3, AlignY = PlanAlignY.Stretch, Margin = new PlanThickness(5, 5, 5, 5) }, root.Children[2].Placement);
            // "top" is the top edge's middle.
            Assert.Equal(new PlanPlacement { Row = 0, AlignX = PlanAlignX.Center, AlignY = PlanAlignY.Top }, root.Children[3].Placement);
            // Nothing written, nothing set: the root has no placement, and a stack without "orientation" keeps the default.
            Assert.Equal(PlanPlacement.None, root.Placement);
            Assert.Null(root.Children[1].Orientation);
        }

        [Theory]
        [InlineData("coverGrid")]
        [InlineData("shelves")]
        [InlineData("padList")]
        [InlineData("rail")]
        public void ANodeTypeNotDrawnYetIsAnError(string type)
        {
            var (_, problems) = Resolve($$"""{ "type": "layer", "children": [ { "type": "spacer" }, { "type": "{{type}}" } ] }""");
            Assert.True(problems.Exists(p => p.IsError && p.Path == "$.variants.default.children[1].type"), string.Join("\n", problems));
        }

        [Fact]
        public void AWhenIsResolvedWithItsFeedValueAndNot()
        {
            var (plan, problems) = Resolve("""
                { "type": "layer", "children": [
                  { "type": "part", "name": "home.quickResume.strip", "when": { "feed": "home.quick-resume.placement", "is": "strip" } },
                  { "type": "spacer", "when": { "feed": "home.quick-resume", "not": true } } ] }
                """);
            Assert.Empty(problems);
            var strip = plan!.Root.Children[0].When!;
            Assert.Equal("home.quick-resume.placement", strip.Feed);
            Assert.Equal("strip", strip.Is!.Text);
            Assert.False(strip.Not);
            var spacer = plan.Root.Children[1].When!;
            Assert.Null(spacer.Is);
            Assert.True(spacer.Not);
        }

        [Fact]
        public void ATokenWhereANumberGoesIsAnErrorUntilTokenValuesAreApplied()
        {
            var (_, problems) = Resolve("""{ "type": "layer", "children": [ { "type": "spacer", "width": "homeRow.focusHeight" } ] }""");
            AssertOnlyError(problems, "$.variants.default.children[0].width");

            (_, problems) = Resolve("""{ "type": "layer", "children": [ { "type": "spacer", "margin": [8, "homeRow.rowLeft"] } ] }""");
            AssertOnlyError(problems, "$.variants.default.children[0].margin[1]");

            (_, problems) = Resolve("""{ "type": "stack", "spacing": "homeRow.tileGap" }""");
            AssertOnlyError(problems, "$.variants.default.spacing");
        }

        [Fact]
        public void APartPlacedTwiceIsAnError()
        {
            var (_, problems) = Resolve("""
                { "type": "layer", "children": [ { "type": "part", "name": "home.jumpLabel" }, { "type": "part", "name": "home.jumpLabel" } ] }
                """);
            AssertOnlyError(problems, "$.variants.default.children[1].name");
        }

        [Fact]
        public void AGridPlaceOutsideAGridIsAnError()
        {
            var (_, problems) = Resolve("""{ "type": "stack", "children": [ { "type": "spacer", "row": 1 } ] }""");
            AssertOnlyError(problems, "$.variants.default.children[0]");
        }

        [Fact]
        public void AMissingVariantIsAnError()
        {
            var parsed = new List<LayoutProblem>();
            var layout = LayoutParser.ParseLayout(File, """{ "surface": "home", "variants": { "default": { "type": "layer" } } }""", parsed);
            var problems = new List<LayoutProblem>();
            Assert.Null(LayoutResolver.Resolve(layout!, LayoutFile.TvVariant, problems));
            AssertOnlyError(problems, "$.variants");
        }
    }
}
