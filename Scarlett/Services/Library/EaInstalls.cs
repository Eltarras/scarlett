using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The EA app's installed games. Its own list is encrypted and left alone; each game's folder has the installer's
    /// description beside it, __Installer\installerdata.xml, with the game's IDs, its title in every language and the
    /// programs that start it. The folders come from Windows' installed apps (EA's entries are uninstalled by a program
    /// under EAInstaller) and from the EA app's usual games folder. Games start by a link the EA app answers. None of this
    /// is documented by EA.
    /// </summary>
    internal static class EaInstalls
    {
        /// <summary>What a game's description says. Titles in the order written, the English one first.</summary>
        internal sealed record Description(IReadOnlyList<string> Ids, string? Title, IReadOnlyList<string> Programs);

        internal sealed record Install(string Id, string Name, string Folder);

        /// <summary>A description is a few dozen KB; anything far bigger isn't one.</summary>
        private const int MostBytes = 4 * 1024 * 1024;

        internal static List<Install> Scan(IReadOnlyCollection<WindowsApp> apps)
        {
            var found = new List<Install>();
            foreach (var (folder, name) in Folders(apps, GameFolders()))
            {
                try
                {
                    string file = Path.Combine(folder, "__Installer", "installerdata.xml");
                    var description = !File.Exists(file) ? null
                        : new FileInfo(file).Length > MostBytes ? throw new InvalidDataException("too big")
                        : Read(File.ReadAllBytes(file));
                    if (Resolve(folder, name, description, File.Exists, out string? skipped) is { } install) found.Add(install);
                    else LauncherGames.LogOnce("EA app", folder, skipped ?? "unknown");
                }
                catch (Exception ex) { LauncherGames.LogOnce("EA app", folder, $"unreadable ({ex.Message})"); }
            }
            return found;
        }

        /// <summary>The folders in the EA app's usual place for games that have a description.</summary>
        private static List<string> GameFolders()
        {
            var folders = new List<string>();
            foreach (var programs in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(Environment.GetFolderPath).Distinct())
            {
                string games = Path.Combine(programs, "EA Games");
                try
                {
                    if (programs.Length > 0 && Directory.Exists(games))
                        folders.AddRange(Directory.EnumerateDirectories(games).Where(folder => File.Exists(Path.Combine(folder, "__Installer", "installerdata.xml"))));
                }
                catch (Exception ex) { DebugLogger.Log($"[Library] {games} unreadable: {ex.Message}"); }
            }
            return folders;
        }

        /// <summary>
        /// Each game's folder once: EA's entries in Windows' installed apps, with the name there, then the other ones found.
        /// A game Steam or Epic installed has such an entry too: <see cref="LauncherGames.WithoutDoubles"/> leaves it to them.
        /// </summary>
        internal static List<(string Folder, string? Name)> Folders(IEnumerable<WindowsApp> apps, IEnumerable<string> others)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return apps.Where(IsEas).Select(app => (Folder: LauncherGames.Folder(app.Folder), app.Name))
                .Concat(others.Select(folder => (Folder: LauncherGames.Folder(folder), Name: (string?)null)))
                .Where(game => game.Folder != null && seen.Add(game.Folder)).Select(game => (game.Folder!, game.Name)).ToList();
        }

        /// <summary>EA's games are uninstalled by "…\EAInstaller\&lt;game&gt;\Cleanup.exe" uninstall_game.</summary>
        private static bool IsEas(WindowsApp app) =>
            app.Uninstall is { } command && command.Contains(@"\EAInstaller\", StringComparison.OrdinalIgnoreCase)
            && command.Contains("Cleanup.exe", StringComparison.OrdinalIgnoreCase);

        /// <summary>What a description says, or an exception for a file that isn't one.</summary>
        internal static Description Read(byte[] file)
        {
            var root = Parse(file).Root ?? throw new InvalidDataException("empty");
            IEnumerable<XElement> All(string name) => root.Descendants().Where(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
            string? Attribute(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

            var ids = All("contentID").Select(e => e.Value.Trim()).Where(IsId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // Newer files: gameTitles/gameTitle. Older ones: metadata/localeInfo/title, the language on localeInfo.
            var titles = All("gameTitle").Select(e => (Locale: Attribute(e, "locale"), Title: e.Value.Trim()))
                .Concat(All("localeInfo").Select(e => (Locale: Attribute(e, "locale"),
                    Title: e.Elements().FirstOrDefault(child => child.Name.LocalName.Equals("title", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "")))
                .Where(title => title.Title.Length > 0).ToList();
            string? English(string start) => titles.FirstOrDefault(title => title.Locale?.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true).Title;
            // The English title finds art and details; another language's is better than the folder's name.
            string? name = English("en_US") ?? English("en") ?? titles.FirstOrDefault().Title;
            var programs = All("launcher").SelectMany(e => e.Elements()).Where(e => e.Name.LocalName.Equals("filePath", StringComparison.OrdinalIgnoreCase))
                .Select(e => Program(e.Value)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new Description(ids, name, programs);
        }

        /// <summary>
        /// The file as XML. It says itself how it is written (UTF-8 or UTF-16), and one that says so wrongly is read as the
        /// text it is. Nothing outside the file is ever looked up.
        /// </summary>
        private static XDocument Parse(byte[] file)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            try
            {
                using var reader = XmlReader.Create(new MemoryStream(file), settings);
                return XDocument.Load(reader);
            }
            catch (XmlException)
            {
                using var text = new StreamReader(new MemoryStream(file), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                using var reader = XmlReader.Create(new StringReader(text.ReadToEnd().TrimStart('\uFEFF', ' ', '\r', '\n', '\t')), settings);
                return XDocument.Load(reader);
            }
        }

        /// <summary>
        /// The program in a description's path below the game's folder: "[HKEY_LOCAL_MACHINE\SOFTWARE\…\Install Dir]bin\x.exe",
        /// where the part in brackets names the registry value that holds that folder. Null when there is none.
        /// </summary>
        private static string? Program(string path)
        {
            string program = path[(path.LastIndexOf(']') + 1)..].Trim().Replace('/', '\\').TrimStart('\\');
            return program.Length == 0 || program.Contains(':') || program.Split('\\').Contains("..") ? null : program;
        }

        /// <summary>
        /// The game in a folder, or null with why it is left out. One whose programs are all missing is still being
        /// downloaded, or was deleted and left its description behind.
        /// </summary>
        internal static Install? Resolve(string folder, string? name, Description? description, Func<string, bool> fileExists, out string? skipped)
        {
            skipped = null;
            if (description == null) skipped = "no description in its folder";
            else if (description.Ids.Count == 0) skipped = "no content ID in its description";
            else if (description.Programs.Count > 0 && !description.Programs.Any(program => fileExists(folder + "\\" + program))) skipped = "none of its programs is there";
            else return new Install(description.Ids[0], description.Title ?? (string.IsNullOrWhiteSpace(name) ? LauncherGames.FolderName(folder) : name.Trim()), folder);
            return null;
        }

        /// <summary>An ID as EA writes them ("1026480", "Origin.OFR.50.0001452"): nothing else goes into a link.</summary>
        internal static bool IsId(string id) =>
            id.Length is > 0 and <= 64 && char.IsAsciiLetterOrDigit(id[0]) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');

        /// <summary>
        /// A description can hold several IDs (editions, regions). The first is used, as the EA app's links are used elsewhere
        /// with one.
        /// </summary>
        internal static string LaunchLink(string id) => $"origin2://game/launch/?offerIds={id}";

        /// <summary>The EA app has no link that is known to uninstall a game: this opens its library, which has it.</summary>
        internal const string LibraryLink = "origin2://library/open";

        /// <summary>The games a launch link starts; empty for any other link.</summary>
        internal static IReadOnlyList<string> IdsFromLink(string link)
        {
            const string other = "link2ea://launchgame/";
            if (link.StartsWith(other, StringComparison.OrdinalIgnoreCase)) return Ids(link[other.Length..]);
            if (!link.StartsWith("origin2://game/launch", StringComparison.OrdinalIgnoreCase) && !link.StartsWith("origin://launchgame", StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();
            const string field = "offerIds=";
            int at = link.IndexOf(field, StringComparison.OrdinalIgnoreCase);
            return at < 0 ? Array.Empty<string>() : Ids(link[(at + field.Length)..]);

            static IReadOnlyList<string> Ids(string text) =>
                Uri.UnescapeDataString(text.Split('&', '?', '/')[0]).Split(',').Select(id => id.Trim()).Where(IsId).ToList();
        }
    }
}
