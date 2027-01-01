using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Xbox's web player in a Microsoft Edge window of Scarlett's own (<see cref="XboxWebPlayer"/>): its own profile folder,
    /// so the Microsoft sign-in made in it the first time stays, apart from the player's browser.
    /// </summary>
    internal static class XboxPlayerWindow
    {
        /// <summary>The player's profile folder, which only Scarlett's own Edge window runs on.</summary>
        public static string ProfileDir => _profileDir ??= Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "xbox-player");
        private static string? _profileDir;

        /// <summary>Edge's program, as Windows registers it (App Paths), or where it installs; null when there's none.</summary>
        public static string? EdgePath()
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                try
                {
                    using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
                    if (key?.GetValue(null) is string found && found.Trim('"') is var path && File.Exists(path)) return path;
                }
                catch (Exception ex) { DebugLogger.Log($"[Stream] Edge's App Paths entry: {ex.GetType().Name}"); }
            }
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                var path = Path.Combine(Environment.GetFolderPath(root), @"Microsoft\Edge\Application\msedge.exe");
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>Opens <paramref name="url"/> in the player. Throws when Edge can't be started.</summary>
        public static void Open(string url) => Open(url, ProfileDir);

        /// <summary>The same kind of window on another profile folder of Scarlett's (GeForceNowPlayer's).</summary>
        internal static void Open(string url, string profileDir)
        {
            var edge = EdgePath() ?? throw new InvalidOperationException(L10n.Get("StreamNeedsEdge"));
            Directory.CreateDirectory(profileDir);
            using var process = Process.Start(new ProcessStartInfo(edge, XboxWebPlayer.EdgeArguments(url, profileDir))
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(edge) ?? "",
            });
        }
    }
}
