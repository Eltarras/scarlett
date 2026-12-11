using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// Arranges Settings from Scarlett Default's <c>layouts/settings.json</c>. The layout is resolved once, when the shell
    /// is built, from the package the shell loaded (<see cref="ArrangedShell.ScarlettDefault"/>), and logged as
    /// "[Layout] settings: … ms (…)"; each Settings view (one each time Settings opens, and one when its layout is
    /// switched) is then drawn from that plan with its own rail, page and tiles. When the layout can't be resolved or
    /// drawn, Settings is arranged by <see cref="SettingsLayout.LastResort"/>, which gives the same arrangement, and each
    /// problem is logged under [Layout].
    /// </summary>
    internal static class SettingsArrangement
    {
        /// <summary>The plan every Settings view is drawn from: Scarlett Default's layout, or the last resort when it can't be used.</summary>
        public static LayoutPlan Resolve(ThemeLoadResult scarlettDefault)
        {
            long started = Stopwatch.GetTimestamp();
            var timings = new LayoutTimings();
            var result = SettingsLayout.Resolve(scarlettDefault, timings);
            // The load's problems come first; the shell logged them when it loaded the package.
            for (int i = scarlettDefault.Problems.Count; i < result.Problems.Count; i++) DebugLogger.Log("[Layout] " + result.Problems[i]);
            DebugLogger.Log($"[Layout] settings: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms ({timings}){(result.Plan == null ? " (layout not used: last-resort arrangement)" : "")}");
            return result.Plan ?? SettingsLayout.LastResort();
        }

        /// <summary>
        /// Moves a Settings view's parts (by name, in <paramref name="binding"/>) into the tree <paramref name="plan"/>
        /// gives, drawn into <paramref name="host"/>, or the last resort's when it can't be drawn. Returns the plan drawn.
        /// </summary>
        public static LayoutPlan Draw(LayoutPlan plan, Grid host, SurfaceBinding binding)
        {
            var problems = new List<LayoutProblem>();
            var drawn = LayoutRenderer.TryRender(plan, host, binding, problems);
            if (drawn == null)
            {
                drawn = LayoutRenderer.TryRender(SettingsLayout.LastResort(), host, binding, problems);
                DebugLogger.Log("[Layout] settings: layout not drawn, last-resort arrangement");
            }
            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            return drawn?.Plan ?? SettingsLayout.LastResort();
        }
    }
}
