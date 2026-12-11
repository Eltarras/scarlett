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
    /// Loads a theme, validates it and resolves one surface's layout from it, with the templates the layout draws. Free
    /// of XAML: Home's arrangement uses it for Scarlett Default, and a surface drawn from another theme's layout uses it
    /// the same way.
    /// </summary>
    internal static class SurfaceLayout
    {
        /// <summary>
        /// Loads <paramref name="package"/> (with its bases from <paramref name="findPackage"/>), validates everything it
        /// will use and resolves <paramref name="variant"/> of its layout for <paramref name="surface"/>. The plan is null
        /// when anything is an error; warnings alone don't stop it.
        /// </summary>
        public static SurfaceLayoutResult Build(IPackageFiles package, Func<string, IPackageFiles?> findPackage, string surface,
            string variant = LayoutFile.DefaultVariant, LayoutTimings? timings = null) =>
            Resolve(ThemeLoader.LoadAndValidate(package, findPackage, timings), surface, variant, timings);

        /// <summary>
        /// As <see cref="Build"/>, from a theme already loaded and validated, so a package whose layouts draw several
        /// surfaces is read once: the shell's and Home's come from one load at start-up. The result's problems start with
        /// the load's.
        /// </summary>
        public static SurfaceLayoutResult Resolve(ThemeLoadResult loaded, string surface, string variant = LayoutFile.DefaultVariant,
            LayoutTimings? timings = null)
        {
            var problems = new List<LayoutProblem>(loaded.Problems);
            if (loaded.Theme == null || loaded.HasErrors) return new SurfaceLayoutResult(null, loaded.Theme, problems);
            if (!loaded.Theme.Layouts.TryGetValue(surface, out var layout))
            {
                problems.Add(LayoutProblem.Error("theme.json", "$.layouts", $"The theme has no layout for {surface}, and neither has any theme it builds on."));
                return new SurfaceLayoutResult(null, loaded.Theme, problems);
            }
            long start = Stopwatch.GetTimestamp();
            var plan = LayoutResolver.Resolve(layout, variant, problems, loaded.Theme.Templates, loaded.Theme.ListCursor);
            timings?.AddResolve(start);
            var result = new SurfaceLayoutResult(plan, loaded.Theme, problems);
            return result.HasErrors ? result with { Plan = null } : result;
        }
    }
}
