using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>A remote play app for the PlayStation that the player installs, pairs and signs in to on their own.</summary>
    /// <param name="Id">How the player's pick is saved.</param>
    /// <param name="Name">Its own name, the same in every language.</param>
    /// <param name="DownloadPage">Its makers' page to get it from. Scarlett only opens it.</param>
    internal sealed record PlayStationApp(string Id, string Name, string DownloadPage);

    /// <summary>One that is on this device, with the program it is.</summary>
    internal sealed record PlayStationInstall(PlayStationApp App, string Program);

    /// <summary>
    /// PlayStation remote play (Experimental: ExperimentalFeature.PlayStationTile): one tile in the Library that opens Sony's
    /// PS Remote Play or chiaki-ng, whichever is installed. Here is how they are found and which of them the tile opens; free
    /// of Windows calls. Scarlett keeps the switch and the pick (<see cref="StreamingSettings"/>) and knows nothing of the
    /// console or the account: what the apps save, chiaki-ng's pairing keys and sign-in among it, is never read.
    /// </summary>
    internal static class PlayStationApps
    {
        public static readonly PlayStationApp Sony = new("ps-remote-play", "PS Remote Play", "https://remoteplay.dl.playstation.net/remoteplay/");
        public static readonly PlayStationApp Chiaki = new("chiaki-ng", "chiaki-ng", "https://github.com/chiaki-ng/chiaki-ng/releases/latest");

        /// <summary>Both, in the order they are shown.</summary>
        public static readonly IReadOnlyList<PlayStationApp> All = [Sony, Chiaki];

        public static PlayStationApp? Of(string? id) => All.FirstOrDefault(app => app.Id == id);

        // ── Finding them ────────────────────────────────────────────────

        /// <summary>What chiaki-ng's installer is known by, in 1.10.1 and in the code for 2.0 (AppId in its scripts/chiaki-ng.iss).</summary>
        private const string ChiakiRecord = "{A329DCDE-074D-4C82-959A-3CFAC9A26B1F}_is1";

        /// <summary>chiaki-ng's program is chiaki.exe; the other name is for a version that is called like the app.</summary>
        private static readonly string[] ChiakiPrograms = ["chiaki.exe", "chiaki-ng.exe"];

        /// <summary>
        /// The ones installed, by what their installers told Windows, wherever that put them. A record whose program is gone
        /// counts for nothing, and neither does a copy that was never installed (chiaki-ng also comes as a plain folder).
        /// </summary>
        /// <param name="records">Windows' installed apps.</param>
        /// <param name="programFiles">Windows' folders for programs: Sony's installer may leave its folder out, and it is in one of them.</param>
        public static List<PlayStationInstall> Find(IReadOnlyCollection<WindowsApp> records, IReadOnlyCollection<string> programFiles, Func<string, bool> exists)
        {
            var found = new List<PlayStationInstall>();
            Add(Sony, records.Where(IsSony), record => new[] { record.Folder }.Concat(programFiles.Select(folder => (string?)(folder + @"\Sony\PS Remote Play"))), ["RemotePlay.exe"]);
            Add(Chiaki, records.Where(IsChiaki), record => [record.Folder, Folder(StartUpEntry.Program(record.Uninstall ?? ""))], ChiakiPrograms);
            return found;

            void Add(PlayStationApp app, IEnumerable<WindowsApp> of, Func<WindowsApp, IEnumerable<string?>> folders, string[] programs)
            {
                var program = of.SelectMany(folders).Where(folder => !string.IsNullOrWhiteSpace(folder))
                    .SelectMany(folder => programs.Select(name => folder!.Trim().Trim('"').TrimEnd('\\') + "\\" + name)).FirstOrDefault(exists);
                if (program != null) found.Add(new PlayStationInstall(app, program));
            }
        }

        private static bool IsSony(WindowsApp record) => string.Equals(record.Name?.Trim(), Sony.Name, StringComparison.OrdinalIgnoreCase);

        /// <summary>By its installer's own ID, or its name should a later installer have another ("chiaki-ng version 1.10.1").</summary>
        private static bool IsChiaki(WindowsApp record) => record.Id.Equals(ChiakiRecord, StringComparison.OrdinalIgnoreCase)
            || record.Name?.Trim() is { } name && (name.Equals(Chiaki.Name, StringComparison.OrdinalIgnoreCase) || name.StartsWith(Chiaki.Name + " ", StringComparison.OrdinalIgnoreCase));

        private static string? Folder(string? program) => program?.LastIndexOf('\\') is > 0 and var at ? program[..at] : null;

        // ── Which one ───────────────────────────────────────────────────

        /// <summary>
        /// The app the tile opens: the one picked, or the only one there is. Null when there are two and none was picked yet
        /// (the player is asked), and with none.
        /// </summary>
        public static PlayStationInstall? InUse(IReadOnlyList<PlayStationInstall> installed, string? picked) =>
            installed.FirstOrDefault(install => install.App.Id == picked) ?? (installed.Count == 1 ? installed[0] : null);

        // ── As a stream ─────────────────────────────────────────────────

        /// <summary>The tile's tag in the Library, and the title the stream is opened under.</summary>
        public const string TileKey = "remoteplay:playstation";

        public static StreamTitle Title(string name) => new(name, [TileKey], []);

        /// <summary>The app as the way to the console: which console, and what is played on it, is between the player and the app.</summary>
        public static StreamRoute Route(PlayStationApp app) => new(PlayRoute.PlayStation, app.Id, app.Name, RouteReach.Attemptable);
    }
}
