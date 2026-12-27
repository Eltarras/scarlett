using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>What Scarlett keeps about one game's save backups.</summary>
    public sealed class SaveBackupGame
    {
        /// <summary>The name of its folder in the folder for copies. Kept when the game is renamed, so its copies stay together.</summary>
        public string Folder { get; set; } = "";
        /// <summary>The game it is in Ludusavi's list; null until that is sure or the player said so.</summary>
        public string? Title { get; set; }
        /// <summary>Its saves are in a folder the player picked, in place of what the list says.</summary>
        public bool UsesOwnFolder { get; set; }
        /// <summary>The folders picked, the last one in use. The earlier ones are kept for the copies made of them.</summary>
        public List<string> OwnFolders { get; set; } = new();
        /// <summary>
        /// When it was last started, until its saves were looked at after it closed (Unix seconds): what is left of a
        /// session Scarlett didn't see the end of is backed up at the next start.
        /// </summary>
        public long? Played { get; set; }
        /// <summary>The player was told once that it isn't backed up, and why: no match, not sure, or no saves.</summary>
        public bool Told { get; set; }
        /// <summary>The last backup failed: said in its Options until one works.</summary>
        public bool Failed { get; set; }
        /// <summary>
        /// Copies that aren't whole, by <see cref="CopyName"/>. When a save can't be read, Ludusavi's first copy of a game is
        /// still made, with an empty file in its place: restored, that would wipe the save. These are never offered.
        /// </summary>
        public List<string> Incomplete { get; set; } = new();

        internal static string CopyName(string title, string id) => title + "/" + id;

        internal bool IsWhole(string title, string id) => !Incomplete.Contains(CopyName(title, id));

        /// <summary>The folder its saves are in, when the player picked one.</summary>
        internal string? OwnFolder => UsesOwnFolder && OwnFolders.Count > 0 ? OwnFolders[^1] : null;

        /// <summary>The player's own choice: a game of the list, or a folder.</summary>
        internal void Choose(string? title, string? ownFolder)
        {
            UsesOwnFolder = ownFolder != null;
            if (ownFolder == null) Title = title;
            else
            {
                OwnFolders.RemoveAll(f => f.Equals(ownFolder, StringComparison.OrdinalIgnoreCase));
                OwnFolders.Add(ownFolder);
            }
            Told = Failed = false;
        }

        /// <summary>What a copy was made of, which can be something else than what is chosen now.</summary>
        internal SaveSource SourceOf(string copyTitle, string? gameFolder) =>
            copyTitle == SaveSource.OwnTitle && OwnFolders.Count > 0 ? SaveSource.Own(OwnFolders) : SaveSource.Listed(copyTitle, gameFolder);

        internal SaveSource? Source(string? gameFolder) =>
            OwnFolder is { } own ? SaveSource.Own(own) : Title != null ? SaveSource.Listed(Title, gameFolder) : null;
    }

    /// <summary>save-backups.json, in Scarlett's own data. The copies themselves don't depend on it.</summary>
    public sealed class SaveBackupState
    {
        /// <summary>By the game's key.</summary>
        public Dictionary<string, SaveBackupGame> Games { get; set; } = new();
        /// <summary>
        /// Every folder copies were put in, the present one last. Choosing another moves and deletes nothing: the copies in
        /// the earlier ones stay in a game's list, and can be restored, for as long as the folder is there.
        /// </summary>
        public List<string> Folders { get; set; } = new();
        /// <summary>When Ludusavi's list was last asked for, and when that last failed (Unix seconds).</summary>
        public long? ListAt { get; set; }
        public long? ListFailedAt { get; set; }

        /// <summary>
        /// The game's entry, made when it has none. A game that was removed and added again takes up the copies it had: its
        /// folder's name is only kept from games still in the library (<paramref name="inLibrary"/>).
        /// </summary>
        internal SaveBackupGame For(string key, string name, Func<string, bool> inLibrary)
        {
            if (Games.TryGetValue(key, out var game)) return game;
            var taken = Games.Where(g => inLibrary(g.Key)).Select(g => g.Value.Folder);
            return Games[key] = new SaveBackupGame { Folder = SaveBackupRules.FolderName(name, taken) };
        }

        /// <summary>Notes the folder copies go to now.</summary>
        internal void Use(string folder)
        {
            if (Folders.Count > 0 && Folders[^1].Equals(folder, StringComparison.OrdinalIgnoreCase)) return;
            Folders.RemoveAll(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase));
            Folders.Add(folder);
        }
    }
}
