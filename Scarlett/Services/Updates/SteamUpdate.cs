using Scarlett.Models;
using System;
using System.Globalization;

namespace Scarlett.Services.Updates
{
    /// <summary>
    /// What a Steam game's manifest (appmanifest_*.acf) says of an update. Steam writes it only when it has noticed one, which
    /// can be days after it came out, so no update here means "Steam reports none", never "up to date".
    /// </summary>
    internal static class SteamUpdate
    {
        // The manifest's StateFlags.
        private const int Required = 2, Installed = 4, Running = 256, Paused = 512, Started = 1024;

        /// <summary>Validating, adding files, preallocating, downloading, staging, committing: Steam is at it.</summary>
        private const int AtWork = 0x20000 | 0x40000 | 0x80000 | 0x100000 | 0x200000 | 0x400000;

        /// <summary>The installed game has an update coming, waiting or running.</summary>
        public static bool Due(int flags) => (flags & Installed) != 0 && (flags & (Required | Running | Started | AtWork)) != 0;

        /// <summary>Installed, with nothing left to do.</summary>
        public static bool Finished(int flags) => (flags & Installed) != 0 && !Due(flags);

        /// <summary>Steam has begun with it and didn't stop (a paused one waits for someone to set it going again).</summary>
        public static bool Working(int flags) => Due(flags) && (flags & Paused) == 0 && (flags & (Running | Started | AtWork)) != 0;

        public static int Flags(string? value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int flags) ? flags : 0;

        /// <summary>The game's update, or null for none.</summary>
        /// <param name="field">The manifest's fields by name.</param>
        /// <param name="steamRunning">Without Steam nothing is at work, whatever the manifest was left saying.</param>
        public static GameUpdate? Read(string appId, Func<string, string?> field, bool steamRunning)
        {
            int flags = Flags(field("StateFlags"));
            if (!Due(flags)) return null;
            string? build = Known(field("buildid")), target = Known(field("TargetBuildID"));
            long left = Math.Max(0, Bytes(field("BytesToDownload")) - Bytes(field("BytesDownloaded")));
            return new("steam:" + appId, GameSource.Steam, build, target == build ? null : target, left, Needed: true,
                steamRunning && Working(flags) ? GameUpdatePhase.Working : GameUpdatePhase.Waiting);
        }

        /// <summary>A build ID; Steam writes 0 (or nothing) while it doesn't know it.</summary>
        private static string? Known(string? build) => string.IsNullOrEmpty(build) || build == "0" ? null : build;

        private static long Bytes(string? value) =>
            long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) ? bytes : 0;
    }
}
