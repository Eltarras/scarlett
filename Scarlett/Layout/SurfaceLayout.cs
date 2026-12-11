using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Scarlett.Layout
{
    /// <summary>
    /// How long each stage of building a surface's layout took, in milliseconds: reading the package's files, parsing
    /// them, validating the theme, resolving the variant and drawing it. Logged on one line so the stages can be read
    /// on the device (docs/layout-renderer.md, "Performance rules").
    /// </summary>
    internal sealed class LayoutTimings
    {
        public double Read { get; private set; }
        public double Parse { get; private set; }
        public double Validate { get; private set; }
        public double Resolve { get; private set; }
        public double Draw { get; private set; }

        public void AddRead(long since) => Read += Since(since);
        public void AddParse(long since) => Parse += Since(since);
        public void AddValidate(long since) => Validate += Since(since);
        public void AddResolve(long since) => Resolve += Since(since);
        public void AddDraw(long since) => Draw += Since(since);

        private static double Since(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        /// <summary>"read 0.4, parse 3.1, validate 2.2, resolve 0.3, draw 1.9", for the log.</summary>
        public override string ToString() => string.Format(CultureInfo.InvariantCulture,
            "read {0:0.0}, parse {1:0.0}, validate {2:0.0}, resolve {3:0.0}, draw {4:0.0}", Read, Parse, Validate, Resolve, Draw);
    }

    /// <summary>
    /// The kind of device a layout is arranged for. A living-room PC (the Living-room PC device profile) gets a layout's
    /// <c>tv</c> variant when it has one; everything else, and a living-room PC whose layout has none, gets <c>default</c>.
    /// </summary>
    internal enum LayoutDevice { Handheld, LivingRoom }

    /// <summary>A surface's layout as resolved for drawing (null when it can't be used), the theme it came from and every problem found on the way.</summary>
    internal sealed record SurfaceLayoutResult(LayoutPlan? Plan, LoadedTheme? Theme, IReadOnlyList<LayoutProblem> Problems)
    {
        public bool HasErrors
        {
            get
            {
                foreach (var problem in Problems)
                    if (problem.IsError) return true;
                return false;
            }
        }
    }

    /// <summary>
    /// Loads a theme, validates it and resolves one surface's layout from it, with the templates the layout draws, and
    /// the checks every screen arranged from a layout shares. Free of XAML: the shell's, Home's and the Library's
    /// arrangements use it for Scarlett Default, and a surface drawn from another theme's layout uses it the same way.
    /// </summary>
    internal static class SurfaceLayout
    {
        /// <summary>
        /// The variant of <paramref name="layout"/> a device gets: <c>tv</c> on a living-room PC when the layout has one,
        /// otherwise <c>default</c>. Every surface asks this one question, a layout inherited from Scarlett Default too.
        /// </summary>
        public static string VariantFor(LayoutFile layout, LayoutDevice device) =>
            device == LayoutDevice.LivingRoom && layout.Variants.ContainsKey(LayoutFile.TvVariant) ? LayoutFile.TvVariant : LayoutFile.DefaultVariant;

        /// <summary>
        /// Loads <paramref name="package"/> (with its bases from <paramref name="findPackage"/>) for a handheld, validates
        /// everything it will use and resolves its layout for <paramref name="surface"/>. The plan is null when anything is
        /// an error; warnings alone don't stop it.
        /// </summary>
        public static SurfaceLayoutResult Build(IPackageFiles package, Func<string, IPackageFiles?> findPackage, string surface,
            LayoutTimings? timings = null) =>
            Resolve(ThemeLoader.LoadAndValidate(package, findPackage, timings), surface, timings);

        /// <summary>
        /// As <see cref="Build"/>, from a theme already loaded and validated, so a package whose layouts draw several
        /// surfaces is read once: the shell's and Home's come from one load at start-up. The variant is the one the load's
        /// device gets (<see cref="VariantFor"/>). The result's problems start with the load's.
        /// </summary>
        public static SurfaceLayoutResult Resolve(ThemeLoadResult loaded, string surface, LayoutTimings? timings = null)
        {
            var problems = new List<LayoutProblem>(loaded.Problems);
            if (loaded.Theme == null || loaded.HasErrors) return new SurfaceLayoutResult(null, loaded.Theme, problems);
            if (!loaded.Theme.Layouts.TryGetValue(surface, out var layout))
            {
                problems.Add(LayoutProblem.Error("theme.json", "$.layouts", $"The theme has no layout for {surface}, and neither has any theme it builds on."));
                return new SurfaceLayoutResult(null, loaded.Theme, problems);
            }
            long start = Stopwatch.GetTimestamp();
            var plan = LayoutResolver.Resolve(layout, VariantFor(layout, loaded.Device), problems, loaded.Theme.Templates, loaded.Theme.ListCursor,
                () => loaded.Theme.Values);
            timings?.AddResolve(start);
            var result = new SurfaceLayoutResult(plan, loaded.Theme, problems);
            return result.HasErrors ? result with { Plan = null } : result;
        }

        /// <summary>
        /// As <see cref="Resolve"/>, then <paramref name="check"/> adds what the screen's own code needs of the plan; the
        /// plan is null when that finds an error too.
        /// </summary>
        public static SurfaceLayoutResult ResolveChecked(ThemeLoadResult loaded, string surface, Action<LayoutPlan, List<LayoutProblem>> check,
            LayoutTimings? timings = null)
        {
            var built = Resolve(loaded, surface, timings);
            if (built.Plan == null) return built;
            var problems = new List<LayoutProblem>(built.Problems);
            check(built.Plan, problems);
            var result = built with { Problems = problems };
            return result.HasErrors ? result with { Plan = null } : result;
        }

        /// <summary>
        /// How many times each of a screen's parts (by name) and the smart primitives it supplies its own elements for (by
        /// node type) is placed in a plan.
        /// </summary>
        public static Dictionary<string, int> Placed(LayoutPlan plan, IReadOnlyList<string> parts, IReadOnlyList<string> smart)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in parts) counts[name] = 0;
            foreach (var type in smart) counts[type] = 0;
            foreach (var node in plan.Root.DescendantsAndSelf())
            {
                string? key = node.Type == "part" ? node.Name : node.Type;
                if (key != null && counts.TryGetValue(key, out int count)) counts[key] = count + 1;
            }
            return counts;
        }

        /// <summary>
        /// A screen whose pieces are all its own elements needs each placed exactly once: one left out would be missing from
        /// the screen. The resolver reports a part placed twice already; this reports a smart primitive placed twice, and
        /// any piece left out. <paramref name="whose"/> starts each message ("The shell's").
        /// </summary>
        public static void CheckPlacedOnce(LayoutPlan plan, IReadOnlyList<string> parts, IReadOnlyList<string> smart, string whose,
            List<LayoutProblem> problems)
        {
            foreach (var (name, count) in Placed(plan, parts, smart))
            {
                if (count == 0)
                    problems.Add(LayoutProblem.Error(plan.File, $"$.variants.{plan.Variant}",
                        $"{whose} layout places \"{name}\": without it that piece wouldn't be on the screen."));
                else if (count > 1 && Contains(smart, name))
                    problems.Add(LayoutProblem.Error(plan.File, $"$.variants.{plan.Variant}",
                        $"{whose} layout places the \"{name}\" {count} times. It is one element, so it can be placed once."));
            }
        }

        private static bool Contains(IReadOnlyList<string> names, string name)
        {
            foreach (var n in names)
                if (n == name) return true;
            return false;
        }
    }

    /// <summary>
    /// The pieces a screen's last-resort plan is written with, in code: the arrangement used when its layout can't be,
    /// which the tests hold to the layout. Every node is at "(built in)", and each region gets a path of its own, since
    /// the renderer finds a node's region by its path.
    /// </summary>
    internal static class LastResortPlan
    {
        public const string At = "(built in)";

        /// <summary>A part, by its name.</summary>
        public static PlanNode Part(string name, PlanPlacement? placement = null) => new("part", At) { Name = name, Placement = placement ?? PlanPlacement.None };

        /// <summary>A smart primitive the screen supplies its own element for, by its node type.</summary>
        public static PlanNode Supplied(string type, PlanPlacement? placement = null) => new(type, At) { Placement = placement ?? PlanPlacement.None };

        /// <summary><paramref name="node"/> as a region with the ID <paramref name="id"/> and these moves, each to one target.</summary>
        public static PlanNode Region(PlanNode node, string id, params (string Move, string To)[] moves)
        {
            var named = new Dictionary<string, IReadOnlyList<MoveTarget>>(StringComparer.Ordinal);
            foreach (var (move, to) in moves) named[move] = new[] { new MoveTarget(to) };
            return node with { Id = id, Path = $"{At} {id}", TakesCursor = true, Moves = named };
        }

        /// <summary>The plan for <paramref name="surface"/>'s default variant with this tree, its regions and where the cursor starts.</summary>
        public static LayoutPlan Plan(string surface, PlanNode root, string start) => new(At, surface, LayoutFile.DefaultVariant, root)
        {
            FocusStart = start,
            Regions = LayoutResolver.RegionsOf(root, LayoutCatalog.Surfaces[surface]),
        };
    }
}
