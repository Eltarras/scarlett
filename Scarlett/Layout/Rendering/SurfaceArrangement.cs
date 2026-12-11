using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// Arranges a screen from Scarlett Default's layout for it when the shell is built: resolves the layout from the
    /// package the shell loaded once (<see cref="ArrangedShell.ScarlettDefault"/>), draws it into the screen's view with
    /// the screen's own elements, and falls back to the screen's last-resort plan when the layout can't be resolved or
    /// drawn. Each problem is logged once under [Layout] (the package's own were logged by the shell), and so is the time
    /// it took, as "[Layout] library: … ms (…)". The shell's frame and Home have arrangements of their own
    /// (<see cref="ShellArrangement"/>, <see cref="HomeArrangement"/>), since both can be drawn again from a development
    /// package and Home's code fits the hero's stack.
    /// </summary>
    internal static class SurfaceArrangement
    {
        /// <summary>
        /// Moves the screen's parts and its elements for its smart primitives (by node type, in <paramref name="binding"/>)
        /// out of <paramref name="host"/> into the tree <paramref name="resolve"/> gives from Scarlett Default, or
        /// <paramref name="lastResort"/>'s. Returns the drawn layout (its plan is the one used), or null when not even the
        /// last resort could be drawn.
        /// </summary>
        public static RenderedLayout? Arrange(string surface, ThemeLoadResult scarlettDefault,
            Func<ThemeLoadResult, LayoutTimings, SurfaceLayoutResult> resolve, Func<LayoutPlan> lastResort, Grid host, SurfaceBinding binding)
        {
            long started = Stopwatch.GetTimestamp();
            var timings = new LayoutTimings();
            var result = resolve(scarlettDefault, timings);
            var problems = new List<LayoutProblem>(result.Problems);
            // The load's problems come first; the shell logged them when it loaded the package.
            problems.RemoveRange(0, Math.Min(scarlettDefault.Problems.Count, problems.Count));
            return Draw(surface, result.Plan, lastResort, host, binding, problems, timings, started);
        }

        /// <summary>
        /// Draws <paramref name="plan"/> into <paramref name="host"/>, or <paramref name="lastResort"/>'s plan when it is
        /// null or can't be drawn, then logs every problem and the time since <paramref name="started"/> with each stage's.
        /// </summary>
        private static RenderedLayout? Draw(string surface, LayoutPlan? plan, Func<LayoutPlan> lastResort, Grid host, SurfaceBinding binding,
            List<LayoutProblem> problems, LayoutTimings timings, long started)
        {
            long drawing = Stopwatch.GetTimestamp();
            var drawn = plan != null ? LayoutRenderer.TryRender(plan, host, binding, problems) : null;
            bool usedLastResort = drawn == null;
            if (usedLastResort) drawn = LayoutRenderer.TryRender(lastResort(), host, binding, problems);
            timings.AddDraw(drawing);

            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            DebugLogger.Log($"[Layout] {surface}: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms ({timings}){(usedLastResort ? " (layout not used: last-resort arrangement)" : "")}");
            return drawn;
        }
    }
}
