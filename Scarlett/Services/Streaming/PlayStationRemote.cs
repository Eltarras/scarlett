using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The player's own PlayStation remote play apps (Experimental; the rules are <see cref="PlayStationApps"/>): which are
    /// installed, and starting one. Found with the library's scan and when the settings open, in the background.
    /// </summary>
    internal static class PlayStationRemote
    {
        private static volatile IReadOnlyList<PlayStationInstall> _installed = [];

        /// <summary>The apps on this device, as last looked for.</summary>
        public static IReadOnlyList<PlayStationInstall> Installed => _installed;

        /// <summary>One came or went (any thread).</summary>
        public static event Action? Changed;

        /// <summary>The tile and its settings are there (the Experimental channel).</summary>
        public static bool On => ExperimentalFeatures.IsOn(ExperimentalFeature.PlayStationTile);

        /// <summary>All games has the tile: on, and there is an app to open.</summary>
        public static bool TileShows => On && StreamRoutes.Settings.PlayStation && _installed.Count > 0;

        /// <summary>The app the tile opens; null with none, or when the player hasn't said which of two.</summary>
        public static PlayStationInstall? InUse => PlayStationApps.InUse(_installed, StreamRoutes.Settings.PlayStationApp);

        /// <summary>The player's pick, kept until they make another.</summary>
        public static void Pick(PlayStationApp app)
        {
            if (StreamRoutes.Settings.PlayStationApp == app.Id) return;
            StreamRoutes.Settings.PlayStationApp = app.Id;
            SettingsStore.Save();
        }

        /// <summary>Looks again which are installed; <see cref="Changed"/> comes when that changed. Off the UI thread.</summary>
        public static void Find()
        {
            if (!On) return;
            var programFiles = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
                .Select(Environment.GetFolderPath).Where(folder => folder.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var found = PlayStationApps.Find(WindowsApps.Read(), programFiles, File.Exists);
            if (found.SequenceEqual(_installed)) return;
            DebugLogger.Log($"[Stream] PlayStation apps: {(found.Count == 0 ? "none" : string.Join(", ", found.Select(install => install.App.Name)))}");
            _installed = found;
            Changed?.Invoke();
        }

        /// <summary>
        /// Starts the app as from the Start menu, with nothing said to it: which console, waking it and signing in are the
        /// app's. Through the shell, which may take a moment: off the UI thread. Null when Windows gave no process for it.
        /// </summary>
        public static Process? Start(PlayStationInstall install) =>
            Process.Start(new ProcessStartInfo(install.Program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(install.Program)! });
    }
}
