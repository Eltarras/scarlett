using Scarlett.Services.Streaming;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Moonlight's folder (ToolFolder): a release put in and taken out, and nothing else touched.</summary>
    public sealed class ToolFolderTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("scarlett-tools-").FullName;
        private readonly string _tools;

        public ToolFolderTests()
        {
            _tools = Path.Combine(_root, "tools");
            Directory.CreateDirectory(Path.Combine(_tools, "legendary"));
            File.WriteAllText(Path.Combine(_tools, "legendary", "legendary.exe"), "another program");
            File.WriteAllText(Path.Combine(_root, "library.json"), "the player's");
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private ToolFolder Tool() => new(_tools, "moonlight", "Moonlight.exe");

        private static MemoryStream Zip(params (string Name, string Text)[] files)
        {
            var zip = new MemoryStream();
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var (name, text) in files)
                    using (var writer = new StreamWriter(archive.CreateEntry(name).Open())) writer.Write(text);
            zip.Position = 0;
            return zip;
        }

        /// <summary>Everything there, beside the program's own folder.</summary>
        private void OthersAreThere()
        {
            Assert.Equal("another program", File.ReadAllText(Path.Combine(_tools, "legendary", "legendary.exe")));
            Assert.Equal("the player's", File.ReadAllText(Path.Combine(_root, "library.json")));
        }

        [Fact]
        public void A_release_is_there_once_it_is_unpacked()
        {
            var tool = Tool();
            Assert.False(tool.Has("1"));
            tool.Unpack(Zip(("Moonlight.exe", "one"), ("qml/a.txt", "a")), "1");
            Assert.True(tool.Has("1"));
            Assert.False(tool.Has("2"));
            Assert.Equal("a", File.ReadAllText(Path.Combine(_tools, "moonlight", "qml", "a.txt")));
            Assert.Equal(new[] { "legendary", "moonlight" }, Directory.GetDirectories(_tools).Select(Path.GetFileName).OrderBy(n => n));
        }

        [Fact]
        public void A_newer_release_keeps_what_the_program_wrote_itself()
        {
            var tool = Tool();
            tool.Unpack(Zip(("Moonlight.exe", "one")), "1");
            File.WriteAllText(Path.Combine(tool.Folder, "Moonlight.ini"), "keys");
            tool.Unpack(Zip(("Moonlight.exe", "two")), "2");
            Assert.True(tool.Has("2"));
            Assert.Equal("two", File.ReadAllText(tool.Program));
            Assert.Equal("keys", File.ReadAllText(Path.Combine(tool.Folder, "Moonlight.ini")));
        }

        [Fact]
        public void What_leads_out_of_the_folder_or_is_not_the_program_is_refused()
        {
            Assert.ThrowsAny<IOException>(() => Tool().Unpack(Zip(("Moonlight.exe", "x"), ("../../library.json", "gone")), "1"));
            Assert.Throws<InvalidDataException>(() => Tool().Unpack(Zip(("Other.exe", "x")), "1"));
            Assert.Throws<InvalidDataException>(() => Tool().Unpack(new MemoryStream(new byte[100]), "1"));
            Assert.False(Tool().Has("1"));
            OthersAreThere();
        }

        [Fact]
        public void Removing_takes_the_programs_folder_and_nothing_else()
        {
            var tool = Tool();
            tool.Remove(); // nothing there yet
            tool.Unpack(Zip(("Moonlight.exe", "one")), "1");
            Directory.CreateDirectory(Path.Combine(_tools, "moonlight.new"));
            tool.Remove();
            Assert.Equal(new[] { "legendary" }, Directory.GetDirectories(_tools).Select(Path.GetFileName));
            OthersAreThere();
        }

        [Theory]
        [InlineData("")]
        [InlineData("..")]
        [InlineData(".")]
        [InlineData("a/b")]
        [InlineData("a\\b")]
        [InlineData("C:\\Games")]
        [InlineData("/games")]
        public void It_can_only_be_a_folder_in_the_tools_folder(string name) => Assert.Throws<ArgumentException>(() => new ToolFolder(_tools, name, "Moonlight.exe"));

        [Theory]
        [InlineData("")]
        [InlineData("tools")]
        [InlineData("..")]
        public void The_tools_folder_is_a_whole_path(string tools) => Assert.Throws<ArgumentException>(() => new ToolFolder(tools, "moonlight", "Moonlight.exe"));
    }
}
