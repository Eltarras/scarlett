using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// Arranges Home's parts from Scarlett Default's <c>layouts/home.json</c> when the shell is built. The package is
    /// embedded in the app (resources named <see cref="ResourcePrefix"/> and the file's path in the package). When the
    /// layout can't be used, each problem is logged once under [Layout] and Home is arranged by
    /// <see cref="HomeLayout.LastResort"/>, so it still works. The time it took is logged as "[Layout] home: … ms".
    /// </summary>
    internal static class HomeArrangement
    {
        /// <summary>How Scarlett Default's files are named in the app's resources (Scarlett.csproj).</summary>
        public const string ResourcePrefix = "Scarlett.Themes.scarlett.default/";

        /// <summary>
        /// Moves Home's parts out of <paramref name="homeView"/> into the layout's tree, which then fills it, with
        /// <paramref name="row"/> as the carousel. Returns the stack that holds the hero's lines, for Home's code.
        /// </summary>
        public static StackPanel Arrange(Grid homeView, IReadOnlyDictionary<string, FrameworkElement> parts, FrameworkElement row)
        {
            long started = Stopwatch.GetTimestamp();
            var timings = new LayoutTimings();
            var result = HomeLayout.Build(new EmbeddedPackageFiles(typeof(HomeArrangement).Assembly, ResourcePrefix), timings);
            var problems = new List<LayoutProblem>(result.Problems);
            // Scarlett Default's Home binds no feed: it is drawn before Home's model exists, so none is handed over.
            var binding = new SurfaceBinding
            {
                Parts = parts,
                Smart = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal) { ["carousel"] = row },
                Dispatcher = homeView.DispatcherQueue,
            };
            long drawing = Stopwatch.GetTimestamp();
            RenderedLayout? drawn = null;
            if (result.Plan != null) drawn = TryRender(result.Plan, homeView, binding, problems);

            bool lastResort = drawn?.Elements.GetValueOrDefault(HomeLayout.HeroStack) is not StackPanel;
            if (lastResort)
            {
                if (drawn != null)
                {
                    problems.Add(LayoutProblem.Error(result.Plan!.File, "$", $"The element drawn for \"{HomeLayout.HeroStack}\" isn't a stack."));
                    drawn.Dispose();
                }
                drawn = TryRender(HomeLayout.LastResort(), homeView, binding, problems);
            }
            timings.AddDraw(drawing);

            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            DebugLogger.Log($"[Layout] home: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms ({timings}){(lastResort ? " (layout not used: last-resort arrangement)" : "")}");
            return drawn?.Elements.GetValueOrDefault(HomeLayout.HeroStack) as StackPanel ?? new StackPanel();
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
                return null;
            }
        }
    }
}
