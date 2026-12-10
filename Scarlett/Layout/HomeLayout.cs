using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Layout
{
    /// <summary>Home's layout as resolved for drawing, or null when it can't be used, with every problem found on the way.</summary>
    internal sealed record HomeLayoutResult(LayoutPlan? Plan, IReadOnlyList<LayoutProblem> Problems);

    /// <summary>
    /// What Home's code needs of its layout, free of XAML: its parts by name, the container its code adjusts, the
    /// checks a plan must pass before Home is drawn from it, and the last-resort arrangement used when it can't be.
    /// </summary>
    internal static class HomeLayout
    {
        public const string Surface = "home";

        public const string Dock = LayoutCatalog.QuickResumeDock, Source = "home.hero.source", Title = "home.hero.title", Meta = "home.hero.meta",
            Friends = "home.hero.friends", Buttons = "home.hero.buttons", Stats = "home.hero.stats", Strip = LayoutCatalog.QuickResumeStrip,
            JumpLabel = "home.jumpLabel", Empty = "home.empty";

        /// <summary>Every Home part, in the order today's Home stacks them (back to front).</summary>
        public static readonly IReadOnlyList<string> Parts = new[] { Dock, Source, Title, Meta, Friends, Buttons, Stats, Strip, JumpLabel, Empty };

        /// <summary>
        /// The ID of the stack that holds the hero's lines. Home's code fits it to the screen (its top margin and its
        /// spacing shrink on a short screen, and the hero moves up for the strip), so a layout must have it.
        /// </summary>
        public const string HeroStack = "hero";

        /// <summary>
        /// Loads Scarlett Default, validates it and resolves Home's default variant. The plan is null when anything is
        /// an error; warnings alone don't stop it.
        /// </summary>
        public static HomeLayoutResult Build(IPackageFiles scarlettDefault)
        {
            var problems = new List<LayoutProblem>();
            var loaded = ThemeLoader.LoadAndValidate(scarlettDefault, id => id == ThemeLoader.DefaultId ? scarlettDefault : null);
            problems.AddRange(loaded.Problems);
            if (loaded.Theme == null || loaded.HasErrors) return new HomeLayoutResult(null, problems);
            if (!loaded.Theme.Layouts.TryGetValue(Surface, out var layout))
            {
                problems.Add(LayoutProblem.Error("theme.json", "$.layouts", "Scarlett Default has no layout for Home."));
                return new HomeLayoutResult(null, problems);
            }
            var plan = LayoutResolver.Resolve(layout, LayoutFile.DefaultVariant, problems);
            if (plan != null) Check(plan, problems);
            return new HomeLayoutResult(problems.Any(p => p.IsError) ? null : plan, problems);
        }

        /// <summary>What Home's code needs beyond what the validator checks: the hero's stack and exactly one row.</summary>
        public static void Check(LayoutPlan plan, List<LayoutProblem> problems)
        {
            var hero = plan.Find(HeroStack);
            if (hero == null || hero.Type != "stack")
                problems.Add(LayoutProblem.Error(plan.File, $"$.variants.{plan.Variant}",
                    $"Home's layout needs a \"stack\" with the id \"{HeroStack}\" for the hero's lines: Home fits it to the screen."));
            var rows = plan.Root.DescendantsAndSelf().Where(n => n.Type == "carousel").ToList();
            if (rows.Count != 1)
                problems.Add(LayoutProblem.Error(plan.File, rows.Count == 0 ? $"$.variants.{plan.Variant}" : rows[1].Path,
                    "Home's layout places its row, the \"carousel\", exactly once."));
        }

        /// <summary>How many times each Home part and the row are placed in a plan, by part name and "carousel".</summary>
        public static Dictionary<string, int> Placed(LayoutPlan plan)
        {
            var counts = Parts.Append("carousel").ToDictionary(p => p, _ => 0, StringComparer.Ordinal);
            foreach (var node in plan.Root.DescendantsAndSelf())
            {
                string? key = node.Type == "carousel" ? "carousel" : node.Type == "part" ? node.Name : null;
                if (key != null) counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            return counts;
        }

        /// <summary>
        /// A plain arrangement for when Home's layout can't be used, so Home still works: the panel at the top right,
        /// the hero's lines in a stack at the top left, the strip, label and row at the bottom and the empty text in the
        /// middle. It has none of the layout's margins; the row keeps its height, which its code draws within.
        /// </summary>
        public static LayoutPlan LastResort()
        {
            const string at = "(built in)";
            PlanNode Part(string name, PlanPlacement? placement = null) => new("part", at) { Name = name, Placement = placement ?? PlanPlacement.None };
            var root = new PlanNode("layer", at)
            {
                Children = new[]
                {
                    Part(Dock, new PlanPlacement { AlignX = PlanAlignX.Right, AlignY = PlanAlignY.Top }),
                    new PlanNode("stack", at)
                    {
                        Id = HeroStack,
                        Placement = new PlanPlacement { AlignX = PlanAlignX.Left, AlignY = PlanAlignY.Top },
                        Children = new[]
                        {
                            Part(Source), Part(Title), Part(Meta), Part(Friends),
                            new PlanNode("stack", at) { Orientation = PlanOrientation.Horizontal, Children = new[] { Part(Buttons), Part(Stats) } },
                        },
                    },
                    new PlanNode("stack", at)
                    {
                        Placement = new PlanPlacement { AlignY = PlanAlignY.Bottom },
                        Children = new[] { Part(Strip), Part(JumpLabel), new PlanNode("carousel", at) { Placement = new PlanPlacement { Height = 232 } } },
                    },
                    Part(Empty, new PlanPlacement { AlignX = PlanAlignX.Center, AlignY = PlanAlignY.Center }),
                },
            };
            return new LayoutPlan(at, Surface, LayoutFile.DefaultVariant, root);
        }
    }
}
