using Scarlett.Models;
using System;
using System.IO;

namespace Scarlett.Services
{
    /// <summary>
    /// How the loading screen recognises a launched game's (or app's) processes: by install folder, or by package family
    /// for packaged (Store / Xbox) titles. Kept free of Windows calls so it can be tested.
    /// </summary>
    public static class LaunchIdentity
    {
        /// <summary>
        /// The package family of a packaged title, or null. Xbox games keep it as their store id; apps added from
        /// "Store apps" are launched by AppUserModelID ("Family!App"), so it's the part before the '!'.
        /// </summary>
        public static string? PackageFamily(Game game)
        {
            if (game.Source == GameSource.Xbox) return string.IsNullOrEmpty(game.SourceId) ? null : game.SourceId;
            if (game.LaunchKind != LaunchKind.Aumid) return null;
            int bang = game.LaunchTarget.IndexOf('!');
            return bang > 0 ? game.LaunchTarget[..bang] : null;
        }

        /// <summary>True when the launch target is a Windows shortcut, whose own folder says nothing about the program.</summary>
        public static bool IsShortcut(string target) => target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The folder the title's processes run from, with a trailing backslash, or null when it isn't known or is too broad
        /// (a drive root). <paramref name="resolveShortcut"/> turns a .lnk into the program it points at.
        /// </summary>
        public static string? InstallDir(Game game, Func<string, string?>? resolveShortcut = null)
        {
            string? dir = game.InstallDir;
            if (dir == null && game.LaunchKind == LaunchKind.Exe)
            {
                var target = game.LaunchTarget;
                if (IsShortcut(target)) target = resolveShortcut?.Invoke(target) ?? "";
                dir = target.Length > 0 ? Path.GetDirectoryName(target) : null;
            }
            return string.IsNullOrEmpty(dir) || dir.TrimEnd('\\').Length <= 3 ? null : dir.TrimEnd('\\') + "\\";
        }
    }
}
