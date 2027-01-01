using Scarlett.Services.Library;
using System;
using System.Diagnostics;
using System.IO;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// GeForce NOW on this device (Experimental; the rules are <see cref="GeForceNow"/>): whether NVIDIA's app is installed, and
    /// opening it or the website. Looked for with the library's scan and when the settings open, in the background.
    /// </summary>
    internal static class GeForceNowPlayer
    {
        private static volatile string? _program;

        /// <summary>NVIDIA's app, as last looked for; null when it isn't installed.</summary>
        public static string? Program => _program;

        /// <summary>The app came or went (any thread).</summary>
        public static event Action? Changed;

        /// <summary>The tile and its settings are there (the Experimental channel).</summary>
        public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.GeForceNowTile);

        /// <summary>The switch in Settings as it stands.</summary>
        public static bool SwitchedOn => GeForceNow.Shows(StreamRoutes.Settings.GeForceNow, _program != null);

        public static bool TileShows => On && SwitchedOn;

        public static bool UsesWebsite => GeForceNow.UsesWebsite(StreamRoutes.Settings.GeForceNowIn, _program != null);

        /// <summary>Looks again whether the app is installed; <see cref="Changed"/> comes when that changed. Off the UI thread.</summary>
        public static void Find()
        {
            if (!On) return;
            var found = GeForceNow.Find(WindowsApps.LinkProgram(GeForceNow.Link, GeForceNow.Program),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), File.Exists);
            if (string.Equals(found, _program, StringComparison.OrdinalIgnoreCase)) return;
            DebugLogger.Log($"[Stream] NVIDIA's GeForce NOW app: {(found == null ? "not installed" : "installed")}");
            _program = found;
            Changed?.Invoke();
        }

        /// <summary>
        /// Starts the app as from the Start menu, with nothing said to it: signing in and picking a game are the app's. Through
        /// the shell, which may take a moment: off the UI thread. Null when Windows gave no process for it.
        /// </summary>
        public static Process? Start(string program) =>
            Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program)! });

        // ── The website ─────────────────────────────────────────────────

        /// <summary>The website's profile folder, its own: the NVIDIA sign-in made there stays apart from Xbox's and the player's browser.</summary>
        public static string ProfileDir => _profileDir ??= Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "geforcenow-player");
        private static string? _profileDir;

        /// <summary>Opens the website in an Edge window of Scarlett's. Throws when Edge can't be started.</summary>
        public static void OpenWebsite() => XboxPlayerWindow.Open(GeForceNow.Website, ProfileDir);
    }
}
