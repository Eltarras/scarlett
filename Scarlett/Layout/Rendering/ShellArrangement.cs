using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using System.Collections.Generic;
using System.Diagnostics;

namespace Scarlett.Layout.Rendering
{
    /// <summary>
    /// The frame as drawn (null only when not even the last resort could be drawn; its header buttons are its regions,
    /// read by nothing yet) and Scarlett Default as loaded for it, which Home is arranged from next without reading the
    /// package again.
    /// </summary>
    internal sealed record ArrangedShell(RenderedLayout? Layout, ThemeLoadResult ScarlettDefault);

    /// <summary>
    /// Arranges the shell's frame (the backdrop, the place the showing tab goes, the header and the footer's hints) from
    /// Scarlett Default's <c>layouts/shell.json</c>, once, when the shell is built and before Home is arranged inside it.
    /// The package is the one embedded in the app (<see cref="HomeArrangement.ResourcePrefix"/>). When the layout can't
    /// be used, each problem is logged once under [Layout] and the frame is arranged by
    /// <see cref="ShellLayout.LastResort"/>, which gives the same arrangement. The time it took is logged as
    /// "[Layout] shell: … ms", with the time spent reading, parsing and validating the whole package, which is done here
    /// once for the shell and Home. The frame binds no feed, so nothing here runs again after start-up.
    /// </summary>
    internal static class ShellArrangement
    {
        /// <summary>
        /// Moves the frame's parts and the shell's own elements for its smart primitives (by node type) out of
        /// <paramref name="frame"/> into the layout's tree, which then fills it.
        /// </summary>
        public static ArrangedShell Arrange(Grid frame, IReadOnlyDictionary<string, FrameworkElement> parts, IReadOnlyDictionary<string, FrameworkElement> smart)
        {
            long started = Stopwatch.GetTimestamp();
            var timings = new LayoutTimings();
            var package = new EmbeddedPackageFiles(typeof(ShellArrangement).Assembly, HomeArrangement.ResourcePrefix);
            var loaded = ThemeLoader.LoadAndValidate(package, id => id == ThemeLoader.DefaultId ? package : null, timings);
            var result = ShellLayout.Resolve(loaded, timings);
            var problems = new List<LayoutProblem>(result.Problems);

            var binding = new SurfaceBinding { Parts = parts, Smart = smart, Dispatcher = frame.DispatcherQueue };
            long drawing = Stopwatch.GetTimestamp();
            var drawn = result.Plan != null ? LayoutRenderer.TryRender(result.Plan, frame, binding, problems) : null;
            bool lastResort = drawn == null;
            if (lastResort) drawn = LayoutRenderer.TryRender(ShellLayout.LastResort(), frame, binding, problems);
            timings.AddDraw(drawing);

            foreach (var problem in problems) DebugLogger.Log("[Layout] " + problem);
            DebugLogger.Log($"[Layout] shell: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.0} ms ({timings}){(lastResort ? " (layout not used: last-resort arrangement)" : "")}");
            return new ArrangedShell(drawn, loaded);
        }
    }
}
