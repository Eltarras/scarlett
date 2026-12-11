using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>
    /// What the shell's code needs of its layout, free of XAML: the frame's parts and smart primitives by name, the check
    /// a plan must pass before the frame is drawn from it, and the last-resort arrangement used when it can't be.
    /// </summary>
    internal static class ShellLayout
    {
        public const string Surface = "shell";

        public const string Backdrop = "shell.backdrop", Content = "shell.content", Profile = "shell.profile", Downloads = "shell.downloads",
            Settings = "shell.settings", Power = "shell.power";

        /// <summary>The shell's own elements that its layout places as smart primitives, by node type.</summary>
        public const string Tabs = "tabStrip", Status = "statusArea", Clock = "clock", Hints = "hints";

        /// <summary>The parts a shell layout places, back to front as today's frame stacks them.</summary>
        public static readonly IReadOnlyList<string> Parts = new[] { Backdrop, Content, Profile, Downloads, Settings, Power };

        /// <summary>The smart primitives a shell layout places, each the shell's own element.</summary>
        public static readonly IReadOnlyList<string> Smart = new[] { Tabs, Status, Clock, Hints };

        /// <summary>
        /// Loads a theme package (with its bases from <paramref name="findPackage"/>), validates it and resolves the
        /// shell's default variant, then checks it places the whole frame. A package with no <c>shell.json</c> inherits
        /// its base's, so every chain ends at Scarlett Default's. The plan is null when anything is an error.
        /// </summary>
        public static SurfaceLayoutResult Build(IPackageFiles package, Func<string, IPackageFiles?> findPackage, LayoutTimings? timings = null) =>
            Resolve(ThemeLoader.LoadAndValidate(package, findPackage, timings), timings);

        /// <summary>As <see cref="Build"/>, from a theme already loaded and validated.</summary>
        public static SurfaceLayoutResult Resolve(ThemeLoadResult loaded, LayoutTimings? timings = null)
        {
            var built = SurfaceLayout.Resolve(loaded, Surface, LayoutFile.DefaultVariant, timings);
            if (built.Plan == null) return built;
            var problems = new List<LayoutProblem>(built.Problems);
            Check(built.Plan, problems);
            var result = built with { Problems = problems };
            return result.HasErrors ? result with { Plan = null } : result;
        }

        /// <summary>
        /// Whether a theme's frame is Scarlett Default's: the theme is Scarlett Default, or no package in its chain before
        /// Scarlett Default has a <c>shell.json</c>, so it inherits Scarlett Default's.
        /// </summary>
        public static bool IsScarlettDefaults(LoadedTheme theme) =>
            theme.Id == ThemeLoader.DefaultId
            || !theme.Layouts.TryGetValue(Surface, out var layout)
            || layout.File.StartsWith(ThemeLoader.DefaultId + "/", StringComparison.Ordinal);

        /// <summary>
        /// What the shell's code needs beyond what the validator checks: every part and smart primitive of the frame
        /// placed exactly once, since one left out would leave that piece off the screen. (The resolver reports a part
        /// placed twice already; this reports a smart primitive placed twice too.)
        /// </summary>
        public static void Check(LayoutPlan plan, List<LayoutProblem> problems)
        {
            var placed = Placed(plan);
            foreach (var (name, count) in placed)
            {
                if (count == 0)
                    problems.Add(LayoutProblem.Error(plan.File, $"$.variants.{plan.Variant}",
                        $"The shell's layout places \"{name}\": without it that piece of the frame wouldn't be on the screen."));
                else if (count > 1 && Contains(Smart, name))
                    problems.Add(LayoutProblem.Error(plan.File, $"$.variants.{plan.Variant}",
                        $"The shell's layout places the \"{name}\" {count} times. It is one element, so it can be placed once."));
            }
        }

        /// <summary>How many times each of the frame's parts and smart primitives is placed in a plan, by name or node type.</summary>
        public static Dictionary<string, int> Placed(LayoutPlan plan)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in Parts) counts[name] = 0;
            foreach (var type in Smart) counts[type] = 0;
            foreach (var node in plan.Root.DescendantsAndSelf())
            {
                string? key = node.Type == "part" ? node.Name : node.Type;
                if (key != null && counts.TryGetValue(key, out int count)) counts[key] = count + 1;
            }
            return counts;
        }

        /// <summary>
        /// The frame as Scarlett Default's layout arranges it, written in code for when that layout can't be used, so the
        /// shell looks and works as it does with it: the backdrop and the content filling the screen; the header 72 high
        /// at the top with 40 of padding at each side, holding the profile at the left, the tab strip in the middle and
        /// the right-hand group (14 apart, the clock 6 in from the settings button) at the right, each centred down it;
        /// and the hints 48 high at the bottom right with 40 of padding at each side. Its regions (the content and the
        /// header's three buttons), their moves and the start are the layout's too. The tests hold it to the layout.
        /// </summary>
        public static LayoutPlan LastResort()
        {
            const string at = "(built in)";
            PlanNode Part(string name, PlanPlacement? placement = null) => new("part", at) { Name = name, Placement = placement ?? PlanPlacement.None };
            PlanNode Region(PlanNode node, string id, params (string Move, string To)[] moves)
            {
                var named = new Dictionary<string, IReadOnlyList<MoveTarget>>(StringComparer.Ordinal);
                foreach (var (move, to) in moves) named[move] = new[] { new MoveTarget(to) };
                // Each region has a path of its own: the renderer finds a node's region by its path.
                return node with { Id = id, Path = $"{at} {id}", TakesCursor = true, Moves = named };
            }
            PlanNode Supplied(string type, PlanPlacement? placement = null) => new(type, at) { Placement = placement ?? PlanPlacement.None };
            var centreDown = new PlanPlacement { AlignY = PlanAlignY.Center };
            var root = new PlanNode("layer", at)
            {
                Children = new[]
                {
                    Part(Backdrop),
                    Region(Part(Content), "content", ("up", "power")),
                    new PlanNode("layer", at)
                    {
                        Id = "header",
                        Placement = new PlanPlacement { AlignY = PlanAlignY.Top, Height = 72 },
                        Padding = new PlanThickness(40, 0, 40, 0),
                        Children = new[]
                        {
                            Part(Profile, new PlanPlacement { AlignX = PlanAlignX.Left, AlignY = PlanAlignY.Center }),
                            Supplied(Tabs, new PlanPlacement { AlignX = PlanAlignX.Center, AlignY = PlanAlignY.Center }),
                            new PlanNode("stack", at)
                            {
                                Id = "status",
                                Orientation = PlanOrientation.Horizontal,
                                Spacing = 14,
                                Placement = new PlanPlacement { AlignX = PlanAlignX.Right, AlignY = PlanAlignY.Center },
                                Children = new[]
                                {
                                    Region(Part(Downloads), "downloads", ("right", "settings"), ("down", "content"), ("back", "content")),
                                    Supplied(Status, centreDown),
                                    Supplied(Clock, centreDown with { Margin = new PlanThickness(0, 0, 6, 0) }),
                                    Region(Part(Settings), "settings", ("left", "downloads"), ("right", "power"), ("down", "content"), ("back", "content")),
                                    Region(Part(Power), "power", ("left", "settings"), ("down", "content"), ("back", "content")),
                                },
                            },
                        },
                    },
                    new PlanNode(Hints, at)
                    {
                        Placement = new PlanPlacement { AlignX = PlanAlignX.Right, AlignY = PlanAlignY.Bottom, Height = 48 },
                        Padding = new PlanThickness(40, 0, 40, 0),
                    },
                },
            };
            return new LayoutPlan(at, Surface, LayoutFile.DefaultVariant, root)
            {
                FocusStart = "content",
                Regions = LayoutResolver.RegionsOf(root, LayoutCatalog.Surfaces[Surface]),
            };
        }

        private static bool Contains(IReadOnlyList<string> names, string name)
        {
            foreach (var n in names)
                if (n == name) return true;
            return false;
        }
    }
}
