using System;
using System.IO;
using System.Linq;

namespace Scarlett.Layout
{
    /// <summary>What happened when a package file was asked for.</summary>
    internal enum PackageRead { Ok, Missing, TooLarge, Refused, Failed }

    /// <summary>
    /// A theme package's files, by their path relative to the package (forward slashes, as theme.json names them). The
    /// loader reads only through this, so the tests can hand it files from memory and the app a folder.
    /// </summary>
    internal interface IPackageFiles
    {
        /// <summary>Reads a file of at most <paramref name="maxBytes"/> bytes. Never throws.</summary>
        PackageRead TryRead(string relativePath, int maxBytes, out byte[] bytes);
    }

    /// <summary>Which paths a package may name: relative, forward slashes, and never leaving the package's folder.</summary>
    internal static class PackagePaths
    {
        /// <summary>
        /// Whether a path stays inside the package: not empty, not rooted (no leading slash, no drive or scheme), no
        /// backslashes, and no empty, <c>.</c> or <c>..</c> segment.
        /// </summary>
        public static bool IsSafe(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return false;
            if (path.Contains('\\') || path.Contains(':') || path.StartsWith('/')) return false;
            if (path.Any(c => char.IsControl(c))) return false;
            return path.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != "..");
        }
    }

    /// <summary>
    /// A package embedded in an assembly, as Scarlett Default is in the app: each file is a resource named by a prefix
    /// and its path in the package, so it can't be missing or edited on disk and needs no file search. The project may
    /// write the path with backslashes (MSBuild's folder names on Windows); they are read as forward slashes.
    /// </summary>
    internal sealed class EmbeddedPackageFiles : IPackageFiles
    {
        private readonly System.Reflection.Assembly _assembly;
        private readonly System.Collections.Generic.Dictionary<string, string> _resources = new(StringComparer.Ordinal);

        public EmbeddedPackageFiles(System.Reflection.Assembly assembly, string prefix)
        {
            _assembly = assembly;
            foreach (var name in assembly.GetManifestResourceNames())
                if (name.StartsWith(prefix, StringComparison.Ordinal)) _resources[name[prefix.Length..].Replace('\\', '/')] = name;
        }

        /// <summary>Whether the assembly holds any file under the prefix: false for a package that isn't bundled.</summary>
        public bool HasFiles => _resources.Count > 0;

        public PackageRead TryRead(string relativePath, int maxBytes, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (!PackagePaths.IsSafe(relativePath)) return PackageRead.Refused;
            if (!_resources.TryGetValue(relativePath, out var name)) return PackageRead.Missing;
            try
            {
                using var stream = _assembly.GetManifestResourceStream(name);
                if (stream == null) return PackageRead.Missing;
                if (stream.Length > maxBytes) return PackageRead.TooLarge;
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return PackageRead.Ok;
            }
            catch (Exception e) when (e is IOException or NotSupportedException)
            {
                return PackageRead.Failed;
            }
        }
    }

    /// <summary>A package in a folder on disk, as the tests read Scarlett Default from the repository.</summary>
    internal sealed class FolderPackageFiles : IPackageFiles
    {
        private readonly string _root;

        public FolderPackageFiles(string root) => _root = Path.GetFullPath(root);

        public PackageRead TryRead(string relativePath, int maxBytes, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (!PackagePaths.IsSafe(relativePath)) return PackageRead.Refused;
            try
            {
                string full = Path.GetFullPath(Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                // Belt and braces: the path checks above already keep it inside the folder.
                if (!full.StartsWith(_root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return PackageRead.Refused;
                var info = new FileInfo(full);
                if (!info.Exists) return PackageRead.Missing;
                // A link could lead out of the package, so links aren't followed.
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return PackageRead.Refused;
                if (info.Length > maxBytes) return PackageRead.TooLarge;
                bytes = File.ReadAllBytes(full);
                return bytes.Length > maxBytes ? PackageRead.TooLarge : PackageRead.Ok;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return PackageRead.Failed;
            }
        }
    }
}
