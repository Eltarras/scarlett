using Scarlett.Layout;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Scarlett.Authoring
{
    /// <summary>
    /// What theme-check does, apart from reading its arguments: checks a theme package with the app's own loader and
    /// validator, says each problem as one line, and packs a theme folder into a <c>.scarlett-theme</c>. Free of the
    /// console, so the tests run it as the program does.
    /// </summary>
    internal static class ThemeCheck
    {
        public const string Extension = ".scarlett-theme";

        /// <summary>The kinds of file other than the ones theme.json names that a package may carry: a licence, a readme.</summary>
        public static readonly IReadOnlyList<string> TextExtensions = new[] { ".txt", ".md" };

        /// <summary>
        /// Checks a package as Scarlett does when it loads one: the manifest, theme.json, every layout and template, its
        /// bases from <paramref name="findOfficial"/> (the official themes), and everything the validator checks.
        /// </summary>
        public static ThemeLoadResult Check(IPackageFiles package, Func<string, IPackageFiles?> findOfficial) =>
            ThemeLoader.LoadAndValidate(package, findOfficial);

        /// <summary>One problem as a line: <c>file: $.path: error|warning: sentence</c>.</summary>
        public static string Line(LayoutProblem problem) =>
            $"{problem.File}: {problem.Path}: {(problem.IsError ? "error" : "warning")}: {problem.Message}";

        /// <summary>The line after the problems: how many there are, or that there are none.</summary>
        public static string Summary(ThemeLoadResult result)
        {
            int errors = result.Problems.Count(p => p.IsError), warnings = result.Problems.Count - errors;
            var manifest = result.Theme?.Packages[0].Manifest;
            string theme = manifest != null ? $"{manifest.Name} ({manifest.Id} {manifest.Version})" : "The theme";
            if (errors == 0 && warnings == 0) return $"{theme}: no problems.";
            return $"{theme}: {Count(errors, "error")}, {Count(warnings, "warning")}.";
        }

        private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

        // ── Packing ──────────────────────────────────────────────────────────

        /// <summary>What goes into a package and what is left out of the folder, by path inside the package.</summary>
        public sealed record PackContents(IReadOnlyList<string> Files, IReadOnlyList<string> LeftOut);

        /// <summary>
        /// The files a checked theme's package holds: its manifest, its theme.json and every layout and template file
        /// theme.json names (its bases' are theirs), with any <c>.txt</c> or <c>.md</c> file in the folder. Every other
        /// file in the folder is left out, since an import refuses it; hidden files and folders (a name starting with a
        /// dot) are passed over without a word.
        /// </summary>
        public static PackContents Contents(string folder, LoadedTheme theme)
        {
            var own = theme.Packages[0];
            var named = new SortedSet<string>(StringComparer.Ordinal) { ThemeLoader.ManifestFile };
            if (own.Manifest.Theme != null) named.Add(own.Manifest.Theme);
            foreach (var path in own.Definition.Layouts.Values) named.Add(path);
            foreach (var path in own.Definition.Templates.Values)
                if (path != ThemeDefinition.BuiltIn) named.Add(path);

            var files = new SortedSet<string>(named, StringComparer.Ordinal);
            var leftOut = new List<string>();
            string root = Path.GetFullPath(folder);
            foreach (var full in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string path = Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/');
                if (path.Split('/').Any(segment => segment.StartsWith('.'))) continue;
                if (files.Contains(path)) continue;
                if (TextExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) && PackagePaths.IsSafe(path)) files.Add(path);
                else leftOut.Add(path);
            }
            leftOut.Sort(StringComparer.Ordinal);
            return new PackContents(files.ToList(), leftOut);
        }

        /// <summary>
        /// Writes the files to a ZIP at <paramref name="output"/>, in path order with one fixed time on every entry, so the
        /// same files always give the same archive (and the same hash, which names an installed version). It is written
        /// beside the output first and moved over it only when complete. Returns null, or why it couldn't be written.
        /// </summary>
        public static string? Pack(IPackageFiles package, IReadOnlyList<string> files, string output)
        {
            var contents = new List<(string Path, byte[] Bytes)>();
            foreach (var path in files)
            {
                var read = package.TryRead(path, LayoutLimits.MaxFileBytes, out var bytes);
                if (read != PackageRead.Ok) return read == PackageRead.TooLarge
                    ? $"{path} is larger than {LayoutLimits.MaxFileBytes:N0} bytes, the most a theme's file may be."
                    : $"{path} couldn't be read.";
                contents.Add((path, bytes));
            }

            string temporary = output + ".partial";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var (path, bytes) in contents)
                    {
                        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                        entry.LastWriteTime = PackedTime;
                        using var to = entry.Open();
                        to.Write(bytes);
                    }
                }
                File.Move(temporary, output, overwrite: true);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return e.Message;
            }
        }

        /// <summary>The time every packed entry carries.</summary>
        private static readonly DateTimeOffset PackedTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }
}
