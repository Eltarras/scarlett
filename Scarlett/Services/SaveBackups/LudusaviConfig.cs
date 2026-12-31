using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>
    /// What is backed up for a game: a game of Ludusavi's list (<paramref name="Title"/>), with the folder it is installed
    /// in when that is known, or a folder the player picked (<paramref name="OwnFolders"/>).
    /// </summary>
    internal sealed record SaveSource(string Title, string? GameFolder, IReadOnlyList<string>? OwnFolders)
    {
        /// <summary>The name a picked folder is backed up under: one for every game, as each has a folder of its own for its copies.</summary>
        internal const string OwnTitle = "Save folder";

        public static SaveSource Listed(string title, string? gameFolder) => new(title, gameFolder, null);

        /// <param name="folders">One to back up; for a restore every folder the player picked so far, as the copy may be of an earlier one.</param>
        public static SaveSource Own(params IReadOnlyList<string> folders) => new(OwnTitle, null, folders);
    }

    /// <summary>
    /// Ludusavi's settings file, written for the one game a run is for. It is always given with --config: the player's own
    /// Ludusavi, if they have one, is never read or changed. No WinUI: linked into the tests.
    /// </summary>
    internal static class LudusaviConfig
    {
        /// <summary>
        /// The file for this game. Ludusavi finds saves kept in the game's own folder by the name of that folder in one of
        /// its roots, so the real folder is added to the names the list has for the game, by its path from two folders up:
        /// a copy of the same game right beside it then isn't taken for it.
        /// </summary>
        public static string Write(SaveSource source)
        {
            var text = new StringBuilder();
            text.Append("manifest:\n  enable: ").Append(source.OwnFolders == null ? "true" : "false").Append('\n');
            text.Append("release:\n  check: false\n");
            text.Append("cloud:\n  synchronize: false\n");
            var installed = source.GameFolder == null ? null : Root(source.GameFolder);
            if (installed is var (root, _)) text.Append("roots:\n  - store: other\n    path: ").Append(Quoted(Pattern(root))).Append('\n');
            else text.Append("roots: []\n");
            if (source.OwnFolders != null) Custom("override", source.OwnFolders, null);
            else if (installed is var (_, folder)) Custom("extend", [], folder);
            else text.Append("customGames: []\n");
            return text.ToString();

            void Custom(string integration, IReadOnlyList<string> files, string? installDir)
            {
                text.Append("customGames:\n  - name: ").Append(Quoted(source.Title)).Append("\n    integration: ").Append(integration);
                text.Append("\n    files: ").Append('[').AppendJoin(", ", files.Select(f => Quoted(Pattern(f)))).Append(']');
                text.Append("\n    registry: []\n    installDir: ").Append(installDir == null ? "[]" : "[" + Quoted(installDir) + "]").Append('\n');
            }
        }

        /// <summary>The root for a game's folder and the folder's path from it; null for a drive itself.</summary>
        internal static (string Root, string Folder)? Root(string gameFolder)
        {
            var path = Path.TrimEndingDirectorySeparator(gameFolder.Replace('/', '\\'));
            var drive = Path.GetPathRoot(path) ?? "";
            var parts = path[drive.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (drive.Length == 0 || parts.Length == 0) return null;
            int up = Math.Min(2, parts.Length);
            var root = drive.TrimEnd('\\') + "\\" + string.Join('\\', parts[..^up]);
            return (Forward(root), string.Join('/', parts[^up..]));
        }

        /// <summary>A path as Ludusavi's settings take it: they are patterns, where [ and ] have a meaning of their own.</summary>
        internal static string Pattern(string path) =>
            string.Concat(Forward(path).Select(c => c switch { '[' => "[[]", ']' => "[]]", _ => c.ToString() }));

        private static string Forward(string path)
        {
            var forward = path.Replace('\\', '/');
            return forward.Length > 3 ? forward.TrimEnd('/') : forward;
        }

        /// <summary>A YAML string in single quotes, where only the quote itself needs care.</summary>
        private static string Quoted(string text) =>
            "'" + string.Concat(text.Where(c => !char.IsControl(c))).Replace("'", "''") + "'";
    }
}
