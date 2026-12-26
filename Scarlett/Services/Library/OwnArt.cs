using System;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A picture of the player's own as a game's art. It is copied into Scarlett's own folder, so it stays when the original
    /// is moved or deleted, and noted among the picks (art-overrides.json) as "own:" and the copy's name, where the other
    /// picks have an address.
    /// </summary>
    public static class OwnArt
    {
        private const string Prefix = "own:";
        private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".jfif", ".webp", ".bmp" };

        /// <summary>A still picture, by its extension: what the file browser lists.</summary>
        public static bool Accepts(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        /// <summary>The most pictures in one folder that are shown in its list: it draws every row at once.</summary>
        private const int MostShown = 100;

        /// <summary>
        /// Whether the file browser shows a picture itself beside its name. Not in a folder with a great many, and not one
        /// that is only online (OneDrive): showing it would download it.
        /// </summary>
        public static bool Shows(FileAttributes attributes, int inFolder) =>
            inFolder <= MostShown && (attributes & (FileAttributes.Offline | (FileAttributes)0x440000 /* recall on open, on data access */)) == 0;

        /// <summary>A new copy's name: never one used before, since pictures are kept by their path once shown.</summary>
        public static string NewName() => "own_" + Guid.NewGuid().ToString("N");

        /// <summary>The pick that stands for a copy.</summary>
        public static string Pick(string name) => Prefix + name;

        /// <summary>
        /// The copy a pick stands for; null for an address, and for a name <see cref="NewName"/> didn't make (the file can be
        /// edited, and the name goes into a path that is read and deleted).
        /// </summary>
        public static string? NameOf(string? pick)
        {
            if (pick == null || !pick.StartsWith(Prefix + "own_", StringComparison.Ordinal)) return null;
            var name = pick[Prefix.Length..];
            return Guid.TryParseExact(name["own_".Length..], "N", out _) ? name : null;
        }
    }
}
