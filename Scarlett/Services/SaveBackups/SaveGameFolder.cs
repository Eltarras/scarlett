using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>
    /// The folder a game added by hand is installed in, as Ludusavi's list means it: the top one, where the list's paths
    /// begin ("&lt;base&gt;/Saves"). Scarlett only knows the program, which is often deeper (bin\x64, Binaries\Win64).
    /// No WinUI: linked into the tests.
    /// </summary>
    internal static class SaveGameFolder
    {
        /// <param name="installed">The folder a store says it is in; that is the one, when known.</param>
        /// <param name="program">What the game starts with (a shortcut followed to its target).</param>
        /// <param name="runsAs">The program it was seen to run as.</param>
        /// <param name="workingDir">The folder it starts in: used when no program is known.</param>
        /// <param name="shared">Whether many programs share a folder (the desktop, Program Files): never a game's.</param>
        /// <param name="isGamePart">Whether a folder of this name is part of a game (bin, x64).</param>
        /// <param name="exists">Whether a folder is there.</param>
        public static string? Find(string? installed, string? program, string? runsAs, string? workingDir,
            Func<string, bool> shared, Func<string, bool> isGamePart, Func<string, bool> exists)
        {
            if (Usable(installed) is { } known) return known;
            var starts = Top(FolderOf(program));
            var runs = Top(FolderOf(runsAs));
            // A launcher beside or above the game: the outer folder holds both. One somewhere else: the game's own counts.
            if (starts != null && runs != null) return Under(runs, starts) ? starts : runs;
            return runs ?? starts ?? Top(workingDir);

            string? Usable(string? folder)
            {
                if (string.IsNullOrWhiteSpace(folder)) return null;
                var plain = Path.TrimEndingDirectorySeparator(folder.Trim().Replace('/', '\\'));
                return plain.Length > 3 && Path.IsPathFullyQualified(plain) && !shared(plain) ? plain : null;
            }

            string? Top(string? folder)
            {
                var top = Usable(folder);
                if (top == null) return null;
                bool unreal = false;
                while (isGamePart(Path.GetFileName(top)) && Usable(Path.GetDirectoryName(top)) is { } above)
                {
                    unreal = Path.GetFileName(top).Equals("Binaries", StringComparison.OrdinalIgnoreCase);
                    top = above;
                }
                // An Unreal game: Game\Project\Binaries\Win64, with the engine beside the project.
                if (unreal && Usable(Path.GetDirectoryName(top)) is { } game && exists(Path.Combine(game, "Engine"))) top = game;
                return top;
            }
        }

        private static string? FolderOf(string? program) =>
            string.IsNullOrWhiteSpace(program) || !Path.IsPathFullyQualified(program) ? null : Path.GetDirectoryName(program);

        private static bool Under(string path, string folder) =>
            (path + "\\").StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
