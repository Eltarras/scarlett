using System;
using System.Collections.Generic;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// GeForce NOW (Experimental: ExperimentalFeature.GeForceNowTile): one tile in the Library that opens NVIDIA's own app, or
    /// its website in an Edge window of Scarlett's. Here is how the app is found, whether the tile shows and which of the two it
    /// opens; free of Windows calls. Scarlett keeps the switch and the pick (<see cref="StreamingSettings"/>): it doesn't know
    /// which games are there, asks NVIDIA for nothing and never reads what the app or the website saves, the sign-in among it.
    /// </summary>
    internal static class GeForceNow
    {
        /// <summary>Its own name, the same in every language.</summary>
        public const string Name = "GeForce NOW";

        /// <summary>The website that plays the games, and NVIDIA's page to get the app from. Scarlett only opens them.</summary>
        public const string Website = "https://play.geforcenow.com/", DownloadPage = "https://www.nvidia.com/en-us/geforce-now/download/";

        // ── Finding the app ─────────────────────────────────────────────

        /// <summary>The kind of link NVIDIA's installer registers the app for.</summary>
        public const string Link = "geforcenow";

        public const string Program = "GeForceNOW.exe";

        /// <summary>The app's second program, beside the first: a game's shortcut made in the app starts this one.</summary>
        private const string Streamer = "GeForceNOWStreamer.exe";

        /// <summary>
        /// The app's program: beside the one that opens its links, else where NVIDIA's installer puts it, which is in the user's
        /// own folder. Null when it isn't there.
        /// </summary>
        /// <param name="linked">The app's program as its links give it (WindowsApps.LinkProgram); null with none.</param>
        /// <param name="localAppData">This user's folder for programs' data.</param>
        public static string? Find(string? linked, string localAppData, Func<string, bool> exists)
        {
            if (linked != null && exists(linked)) return linked;
            if (localAppData.Length == 0) return null;
            string usual = localAppData.TrimEnd('\\') + @"\NVIDIA Corporation\GeForceNOW\CEF\" + Program;
            return exists(usual) ? usual : null;
        }

        /// <summary>Both programs the app runs as: a game's window may be either's.</summary>
        public static IReadOnlyList<string> Programs(string program) => [program, program[..(program.LastIndexOf('\\') + 1)] + Streamer];

        // ── The tile ────────────────────────────────────────────────────

        /// <summary>The tile's tag in the Library, and the key of the title its stream is opened under.</summary>
        public const string TileKey = "cloud:geforcenow";

        /// <summary>The switch: as the player left it, else on only while NVIDIA's app is installed.</summary>
        public static bool Shows(bool? chosen, bool installed) => chosen ?? installed;

        /// <summary>The website opens: picked, or there is no app.</summary>
        public static bool UsesWebsite(string? picked, bool installed) => !installed || picked == WebTargetId;

        // ── As a stream ─────────────────────────────────────────────────

        /// <summary>What is saved for a pick, and the stream's target.</summary>
        public const string AppTargetId = "app", WebTargetId = "web";

        public static StreamTitle Title => new(Name, [TileKey], []);

        /// <summary>GeForce NOW itself, with no game: that is picked there.</summary>
        public static StreamRoute Route(bool website) =>
            new(PlayRoute.GeForceNow, website ? WebTargetId : AppTargetId, Name, RouteReach.Attemptable);
    }
}
