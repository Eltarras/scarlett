using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The folder one of Scarlett's downloaded programs is unpacked into, straight under its tools folder
    /// (<see cref="PinnedTool"/>): which release is there, a checked one put in it, and all of it taken away. The program keeps
    /// what it writes itself (its settings, its keys) there too, so a newer release goes over the older one. Free of WinUI.
    /// </summary>
    internal sealed class ToolFolder
    {
        private const string VersionName = "scarlett-version.txt", StagingEnd = ".new";
        private readonly string _tools, _name, _program;

        /// <param name="tools">Scarlett's own tools folder, by its whole path.</param>
        /// <param name="name">The folder's name in it: letters and digits, so that it can't be anywhere else.</param>
        public ToolFolder(string tools, string name, string program)
        {
            if (!Path.IsPathFullyQualified(tools)) throw new ArgumentException("Not a whole path.", nameof(tools));
            if (name.Length == 0 || !name.All(char.IsAsciiLetterOrDigit)) throw new ArgumentException("Not a plain name.", nameof(name));
            (_tools, _name, _program) = (tools, name, program);
        }

        public string Folder => Path.Combine(_tools, _name);
        public string Program => Path.Combine(Folder, _program);
        /// <summary>Where the download is held while it is checked and unpacked, beside the folder.</summary>
        public string Download => Folder + ".download";

        public bool Has(string version)
        {
            try { return File.Exists(Program) && File.ReadAllText(Path.Combine(Folder, VersionName)).Trim() == version; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// The release's files over the folder's, its version written last: stopped halfway, it is unpacked again the next
        /// time. Throws <see cref="InvalidDataException"/> for a file that isn't a ZIP with the program in it.
        /// </summary>
        public void Unpack(Stream zip, string version)
        {
            string staging = Folder + StagingEnd, note = Path.Combine(Folder, VersionName);
            DeleteAll(_name + StagingEnd);
            // ExtractToDirectory refuses entries that would land outside the folder.
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true))
            {
                if (archive.GetEntry(_program) == null) throw new InvalidDataException($"{_name}: {_program} isn't in the download");
                archive.ExtractToDirectory(staging);
            }
            Directory.CreateDirectory(Folder);
            File.Delete(note);
            foreach (var file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(Folder, Path.GetRelativePath(staging, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(file, to, overwrite: true);
            }
            DeleteAll(_name + StagingEnd);
            File.WriteAllText(note, version);
        }

        /// <summary>Takes the folder away with everything in it, and nothing beside it.</summary>
        public void Remove()
        {
            DeleteAll(_name + StagingEnd);
            DeleteAll(_name);
        }

        /// <summary>A folder straight in the tools folder, by a name of this class's own. A link there goes without what it leads to.</summary>
        private void DeleteAll(string name)
        {
            string folder = Path.Combine(_tools, name);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
