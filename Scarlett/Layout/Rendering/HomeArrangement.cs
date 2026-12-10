using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// Home as drawn: the layout drawn into HomeView (null only when nothing could be drawn), the stack Home's code fits
    /// the hero's lines in (a stack of its own, out of the tree, when the layout has none for it), the theme the layout
    /// came from (null for Scarlett Default as arranged at start, or when the theme asked for couldn't be loaded), and
    /// whether the layout is Scarlett Default's, which Home's own code drives.
    /// </summary>
    internal sealed record ArrangedHome(RenderedLayout? Layout, StackPanel Hero, LoadedTheme? Theme, bool ScarlettDefaults);

    /// <summary>
    /// Arranges Home's parts from Scarlett Default's <c>layouts/home.json</c> when the shell is built. The package is
    /// embedded in the app (resources named <see cref="ResourcePrefix"/> and the file's path in the package). When the
    /// layout can't be used, each problem is logged once under [Layout] and Home is arranged by
    /// <see cref="HomeLayout.LastResort"/>, so it still works. The time it took is logged as "[Layout] home: … ms".
    /// In Debug builds Home can also be drawn from another bundled package (<see cref="ArrangeTheme"/>), the development
    /// theme of docs/layout-renderer.md's proof.
    /// </summary>
    internal static class HomeArrangement
    {
        /// <summary>How Scarlett Default's files are named in the app's resources (Scarlett.csproj).</summary>
        public const string ResourcePrefix = "Scarlett.Themes.scarlett.default/";

        /// <summary>The development theme: Home as a list of games with a details pane (Debug builds only).</summary>
        public const string DevListHome = "scarlett.dev.list-home";

        /// <summary>
        /// Moves Home's parts out of <paramref name="homeView"/> into the layout's tree, which then fills it, with
        /// <paramref name="row"/> as the carousel. The result holds the stack with the hero's lines, for Home's code.
        /// </summary>
        public static ArrangedHome Arrange(Grid homeView, IReadOnlyDictionary<string, FrameworkElement> parts, FrameworkElement row)
        {
            long started = Stopwatch.GetTimestamp();
            var timings = new LayoutTimings();
            var result = HomeLayout.Build(new EmbeddedPackageFiles(typeof(HomeArrangement).Assembly, ResourcePrefix), timings);
            var problems = new List<LayoutProblem>(result.Problems);
            var drawn = DrawDefault(result.Plan, homeView, parts, row, problems, timings, out bool lastResort);
            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            DebugLogger.Log($"[Layout] home: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms ({timings}){(lastResort ? " (layout not used: last-resort arrangement)" : "")}");
            return new ArrangedHome(drawn, drawn?.Elements.GetValueOrDefault(HomeLayout.HeroStack) as StackPanel ?? new StackPanel(), null, true);
        }

        /// <summary>
        /// Draws Home from the bundled package <paramref name="themeId"/> (with its bases): its own Home layout, bound to
        /// Home's <paramref name="model"/> and its games' fields, or Scarlett Default's when the package inherits it. When
        /// the package isn't bundled, or its layout can't be loaded, validated or drawn, Scarlett Default's is drawn
        /// instead and the result has no theme; every problem goes to <paramref name="problems"/>.
        /// </summary>
        public static ArrangedHome ArrangeTheme(string themeId, Grid homeView, IReadOnlyDictionary<string, FrameworkElement> parts, FrameworkElement row,
            SurfaceModel model, IItemProjection items, List<LayoutProblem> problems)
        {
            var timings = new LayoutTimings();
            var package = Bundled(themeId);
            if (package == null)
            {
                problems.Add(LayoutProblem.Error(themeId, "$", $"\"{themeId}\" isn't a theme package bundled with this build of Scarlett."));
                return Fallback(homeView, parts, row, problems, timings);
            }
            var result = HomeLayout.BuildTheme(package, Bundled, timings);
            problems.AddRange(result.Problems);
            if (result.Plan == null) return Fallback(homeView, parts, row, problems, timings);

            if (HomeLayout.IsScarlettDefaults(result.Plan, result.Theme!))
            {
                // The package keeps Scarlett Default's Home: only its tokens differ.
                var kept = DrawDefault(result.Plan, homeView, parts, row, problems, timings, out bool lastResort);
                return new ArrangedHome(kept, kept?.Elements.GetValueOrDefault(HomeLayout.HeroStack) as StackPanel ?? new StackPanel(),
                    lastResort ? null : result.Theme, true);
            }

            var binding = new SurfaceBinding
            {
                Model = model,
                Items = items,
                Parts = parts,
                Smart = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal) { ["carousel"] = row },
                Dispatcher = homeView.DispatcherQueue,
            };
            long drawing = Stopwatch.GetTimestamp();
            var drawn = TryRender(result.Plan, homeView, binding, problems);
            timings.AddDraw(drawing);
            if (drawn == null) return Fallback(homeView, parts, row, problems, timings);
            DebugLogger.Log($"[Layout] home ({themeId}): {timings}");
            // Home's code fits only Scarlett Default's hero stack; another layout's is its own, so Home gets one out of the tree.
            return new ArrangedHome(drawn, new StackPanel(), result.Theme, false);
        }

        /// <summary>A bundled package's files by its ID, or null when this build doesn't bundle it.</summary>
        public static IPackageFiles? Bundled(string id)
        {
            if (!ThemeLoader.IsPackageId(id)) return null;
            var files = new EmbeddedPackageFiles(typeof(HomeArrangement).Assembly, $"Scarlett.Themes.{id}/");
            return files.HasFiles ? files : null;
        }

        /// <summary>Scarlett Default's Home, drawn when another layout can't be: the theme asked for is left out.</summary>
        private static ArrangedHome Fallback(Grid homeView, IReadOnlyDictionary<string, FrameworkElement> parts, FrameworkElement row,
            List<LayoutProblem> problems, LayoutTimings timings)
        {
            var result = HomeLayout.Build(new EmbeddedPackageFiles(typeof(HomeArrangement).Assembly, ResourcePrefix), timings);
            problems.AddRange(result.Problems);
            var drawn = DrawDefault(result.Plan, homeView, parts, row, problems, timings, out _);
            return new ArrangedHome(drawn, drawn?.Elements.GetValueOrDefault(HomeLayout.HeroStack) as StackPanel ?? new StackPanel(), null, true);
        }

        /// <summary>Draws Scarlett Default's Home plan, or the last-resort arrangement when the plan is missing or can't be drawn.</summary>
        private static RenderedLayout? DrawDefault(LayoutPlan? plan, Grid homeView, IReadOnlyDictionary<string, FrameworkElement> parts,
            FrameworkElement row, List<LayoutProblem> problems, LayoutTimings timings, out bool lastResort)
        {
            // Scarlett Default's Home binds no feed: it is drawn before Home's model exists, so none is handed over.
            var binding = new SurfaceBinding
            {
                Parts = parts,
                Smart = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal) { ["carousel"] = row },
                Dispatcher = homeView.DispatcherQueue,
            };
            long drawing = Stopwatch.GetTimestamp();
            RenderedLayout? drawn = null;
            if (plan != null) drawn = TryRender(plan, homeView, binding, problems);

            lastResort = drawn?.Elements.GetValueOrDefault(HomeLayout.HeroStack) is not StackPanel;
            if (lastResort)
            {
                if (drawn != null)
                {
                    problems.Add(LayoutProblem.Error(plan!.File, "$", $"The element drawn for \"{HomeLayout.HeroStack}\" isn't a stack."));
                    drawn.Dispose();
                }
                drawn = TryRender(HomeLayout.LastResort(), homeView, binding, problems);
            }
            timings.AddDraw(drawing);
            return drawn;
        }

        private static RenderedLayout? TryRender(LayoutPlan plan, Grid homeView, SurfaceBinding binding, List<LayoutProblem> problems)
        {
            try
            {
                return LayoutRenderer.Render(plan, homeView, binding, problems);
            }
            catch (Exception e)
            {
                problems.Add(LayoutProblem.Error(plan.File, "$", $"Drawing the layout failed: {e.GetType().Name}: {e.Message}"));
                // Where it failed, for whoever reads the log: the message alone rarely says which element it was.
                DebugLogger.Log("[Layout] drawing failed at:\n" + e.StackTrace);
                return null;
            }
        }
    }
}
