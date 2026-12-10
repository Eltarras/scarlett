using Scarlett.Layout;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Holds Scarlett Default's Home layout to today's Home: the numbers ShellPage.xaml had before Home was drawn from
    /// the layout, in the same containers and order, with every part and the row placed once and no problems.
    /// </summary>
    public sealed class HomeLayoutTests
    {
        private static LayoutPlan DefaultHome()
        {
            var result = HomeLayout.Build(new FolderPackageFiles(LayoutCatalogTests.DefaultPackageFolder()));
            Assert.Empty(result.Problems.Select(p => p.ToString()));
            Assert.NotNull(result.Plan);
            return result.Plan!;
        }

        private static PlanNode Part(PlanNode parent, int index, string name)
        {
            var node = parent.Children[index];
            Assert.Equal(("part", name), (node.Type, node.Name));
            Assert.Empty(node.Children);
            return node;
        }

        [Fact]
        public void ScarlettDefaultsHomeLoadsValidatesAndResolvesWithNoProblems()
        {
            var plan = DefaultHome();
            Assert.Equal("layouts/home.json", plan.File);
            Assert.Equal(("home", "default"), (plan.Surface, plan.Variant));
        }

        [Fact]
        public void EveryHomePartAndTheRowArePlacedExactlyOnce()
        {
            var placed = HomeLayout.Placed(DefaultHome());
            Assert.Equal(HomeLayout.Parts.Count + 1, placed.Count);
            Assert.All(placed, kv => Assert.True(kv.Value == 1, $"{kv.Key} is placed {kv.Value} times"));
            // The last-resort arrangement places them all once too.
            Assert.All(HomeLayout.Placed(HomeLayout.LastResort()), kv => Assert.True(kv.Value == 1, $"{kv.Key} is placed {kv.Value} times as a last resort"));
        }

        [Fact]
        public void HomeIsArrangedAsTodaysXamlWas()
        {
            var root = DefaultHome().Root;

            // HomeView: one cell, back to front the panel, the hero, the bottom stack and the empty text.
            Assert.Equal("layer", root.Type);
            Assert.Equal(PlanPlacement.None, root.Placement);
            Assert.Equal(4, root.Children.Count);

            // The Quick Resume panel: top right, 0,92,48,0, 360 wide.
            var dock = Part(root, 0, "home.quickResume.dock");
            Assert.Equal(new PlanPlacement { AlignX = PlanAlignX.Right, AlignY = PlanAlignY.Top, Margin = new PlanThickness(0, 92, 48, 0), Width = 360 },
                dock.Placement);

            // The hero: a vertical stack (StackPanel's default) at the top left, 64,124,0,0, 700 wide, 12 apart.
            var hero = root.Children[1];
            Assert.Equal(("stack", HomeLayout.HeroStack), (hero.Type, hero.Id));
            Assert.Null(hero.Orientation);
            Assert.Equal(12.0, hero.Spacing!.Value);
            Assert.Equal(new PlanPlacement { AlignX = PlanAlignX.Left, AlignY = PlanAlignY.Top, Margin = new PlanThickness(64, 124, 0, 0), Width = 700 },
                hero.Placement);
            Assert.Equal(5, hero.Children.Count);
            Assert.Equal(new PlanPlacement { AlignX = PlanAlignX.Left }, Part(hero, 0, "home.hero.source").Placement);
            Assert.Equal(new PlanPlacement { AlignX = PlanAlignX.Left }, Part(hero, 1, "home.hero.title").Placement);
            Assert.Equal(PlanPlacement.None, Part(hero, 2, "home.hero.meta").Placement);
            Assert.Equal(PlanPlacement.None, Part(hero, 3, "home.hero.friends").Placement);

            // The buttons' row: horizontal, 12 apart, 0,6,0,0; the buttons, then the stats 6,0,0,0 and centred vertically.
            var buttonsRow = hero.Children[4];
            Assert.Equal("stack", buttonsRow.Type);
            Assert.Equal(PlanOrientation.Horizontal, buttonsRow.Orientation);
            Assert.Equal(12.0, buttonsRow.Spacing!.Value);
            Assert.Equal(new PlanPlacement { Margin = new PlanThickness(0, 6, 0, 0) }, buttonsRow.Placement);
            Assert.Equal(2, buttonsRow.Children.Count);
            Assert.Equal(PlanPlacement.None, Part(buttonsRow, 0, "home.hero.buttons").Placement);
            Assert.Equal(new PlanPlacement { AlignY = PlanAlignY.Center, Margin = new PlanThickness(6, 0, 0, 0) }, Part(buttonsRow, 1, "home.hero.stats").Placement);

            // The bottom stack: vertical, at the bottom (stretched across), 0,0,0,52, 10 apart.
            var bottom = root.Children[2];
            Assert.Equal("stack", bottom.Type);
            Assert.Null(bottom.Orientation);
            Assert.Equal(10.0, bottom.Spacing!.Value);
            Assert.Equal(new PlanPlacement { AlignY = PlanAlignY.Bottom, Margin = new PlanThickness(0, 0, 0, 52) }, bottom.Placement);
            Assert.Equal(3, bottom.Children.Count);
            Assert.Equal(new PlanPlacement { Margin = new PlanThickness(64, 0, 0, 6) }, Part(bottom, 0, "home.quickResume.strip").Placement);
            Assert.Equal(new PlanPlacement { Margin = new PlanThickness(64, 0, 0, 0) }, Part(bottom, 1, "home.jumpLabel").Placement);
            var row = bottom.Children[2];
            Assert.Equal(("carousel", "row"), (row.Type, row.Id));
            Assert.Equal(new PlanPlacement { Height = 232 }, row.Placement);

            // The empty text, centred.
            Assert.Equal(new PlanPlacement { AlignX = PlanAlignX.Center, AlignY = PlanAlignY.Center }, Part(root, 3, "home.empty").Placement);

            // Nothing else sets a grid's rows or columns.
            Assert.All(root.DescendantsAndSelf(), n => Assert.True(n.Rows == null && n.Columns == null && n.RowSpacing == null && n.ColumnSpacing == null));
        }

        [Fact]
        public void TheNamedMovesAreTodaysForBothQuickResumePlacements()
        {
            var package = new FolderPackageFiles(LayoutCatalogTests.DefaultPackageFolder());
            var theme = ThemeLoader.Load(package, _ => package).Theme!;
            var nodes = theme.Layouts["home"].Variants["default"].DescendantsAndSelf().Where(n => n.Id != null).ToDictionary(n => n.Id!);

            Assert.Equal("row", theme.Layouts["home"].Variants["default"].FocusStart);
            // Up from the row: the strip when it shows, otherwise the hero's buttons (when a game is picked).
            Assert.Equal(new[] { "strip", "buttons" }, nodes["row"].Moves["up"]);
            // Down from the buttons: the strip when it shows, otherwise the row; Right: the panel, when it shows.
            Assert.Equal(new[] { "strip", "row" }, nodes["buttons"].Moves["down"]);
            Assert.Equal(new[] { "dock" }, nodes["buttons"].Moves["right"]);
            // The strip: Up to the buttons, Down to the row.
            Assert.Equal(new[] { "buttons" }, nodes["strip"].Moves["up"]);
            Assert.Equal(new[] { "row" }, nodes["strip"].Moves["down"]);
            // The panel: Left to the buttons, Down past its last card to the row.
            Assert.Equal(new[] { "buttons" }, nodes["dock"].Moves["left"]);
            Assert.Equal(new[] { "row" }, nodes["dock"].Moves["down"]);
            // Up from the top goes to the shell's header, which isn't in Home's layout: no move is named for it.
            Assert.False(nodes["buttons"].Moves.ContainsKey("up"));
            Assert.False(nodes["dock"].Moves.ContainsKey("up"));
        }

        [Fact]
        public void APlanWithoutTheHeroStackOrWithTwoRowsCantBeUsed()
        {
            var problems = new System.Collections.Generic.List<LayoutProblem>();
            var plan = new LayoutPlan("layouts/home.json", "home", "default", new PlanNode("layer", "$.variants.default")
            {
                Children = new[] { new PlanNode("carousel", "$.variants.default.children[0]"), new PlanNode("carousel", "$.variants.default.children[1]") },
            });
            HomeLayout.Check(plan, problems);
            Assert.Equal(2, problems.Count);
            Assert.All(problems, p => Assert.True(p.IsError));
            Assert.Contains(problems, p => p.Path == "$.variants.default.children[1]");

            problems.Clear();
            HomeLayout.Check(HomeLayout.LastResort(), problems);
            Assert.Empty(problems);
        }
    }
}
