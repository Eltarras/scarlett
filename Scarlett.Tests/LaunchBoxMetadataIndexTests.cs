using Microsoft.Data.Sqlite;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LaunchBoxMetadataIndexTests
    {
        [Fact]
        public void SearchesAndReadsCompressedDetailsAndPackedImages()
        {
            string folder = Path.Combine(Path.GetTempPath(), "scarlett-launchbox-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "index.sqlite");
            try
            {
                CreateIndex(path);

                var match = LaunchBoxMetadataIndex.Search(path, "Super Metroid!").Single(r =>
                    r.Platform == "Super Nintendo Entertainment System");
                Assert.Equal("42", match.Id);
                Assert.Equal("Super Metroid", match.Title);
                Assert.Equal("Super Nintendo Entertainment System", match.Platform);
                Assert.Equal("https://images.launchbox-app.com/00112233-4455-6677-8899-aabbccddeeff.jpg", match.ImageUrl);

                var exact = LaunchBoxMetadataIndex.FindExact(path, "Super Metroid!");
                Assert.Equal("43", exact?.Id);
                Assert.Equal("Windows", exact?.Platform);
                Assert.Equal(exact, LaunchBoxMetadataIndex.FindExact(path, "Super Metroid"));
                Assert.Null(LaunchBoxMetadataIndex.FindExact(path, "Super Metroid Redux"));

                var art = Assert.Single(LaunchBoxMetadataIndex.SearchArtwork(path, "Super Metroid", new[] { 1 }));
                Assert.Equal("Box front", art.Kind);
                Assert.Equal(match.ImageUrl, art.ImageUrl);

                var details = LaunchBoxMetadataIndex.Fetch(path, match.Id);
                Assert.NotNull(details);
                Assert.Equal("launchbox", details!.Source);
                Assert.Equal("Super Metroid", details.Title);
                Assert.Equal("A space adventure.", details.Description);
                var screenshot = Assert.Single(details.Screenshots);
                Assert.Equal("https://images.launchbox-app.com/r2_ffeeddcc-bbaa-9988-7766-554433221100.png", screenshot.Url);
                Assert.Equal(screenshot.Url, screenshot.Thumb);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public void IgnoresMissingIndexAndRejectsUnsupportedSchema()
        {
            string folder = Path.Combine(Path.GetTempPath(), "scarlett-launchbox-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                Assert.Empty(LaunchBoxMetadataIndex.Search(Path.Combine(folder, "missing.sqlite"), "Game"));
                string path = Path.Combine(folder, "other.sqlite");
                using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
                {
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL); INSERT INTO meta VALUES ('schema', '2');";
                    command.ExecuteNonQuery();
                }
                Assert.Throws<InvalidDataException>(() => LaunchBoxMetadataIndex.Search(path, "Game"));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Fact]
        public void BuildsTheLocalIndexFromLaunchBoxMetadataZip()
        {
            string folder = Path.Combine(Path.GetTempPath(), "scarlett-launchbox-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string archivePath = Path.Combine(folder, "Metadata.zip");
            string indexPath = Path.Combine(folder, "LaunchBox", "index.sqlite");
            try
            {
                using (var file = File.Create(archivePath))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                {
                    AddXml(zip, "Metadata.xml", """
                        <LaunchBox>
                          <Game><DatabaseID>42</DatabaseID><Name>Super Metroid</Name><Platform>Super Nintendo Entertainment System</Platform><ReleaseYear>1994</ReleaseYear><Overview>A space &amp; time adventure.</Overview><Developer>Nintendo</Developer><Genres>Action; Platform</Genres></Game>
                          <GameAlternateName><DatabaseID>42</DatabaseID><AlternateName>Metroid 3</AlternateName></GameAlternateName>
                          <GameImage><DatabaseID>42</DatabaseID><Type>Box - Front</Type><Region>North America</Region><FileName>00112233-4455-6677-8899-aabbccddeeff.jpg</FileName></GameImage>
                          <GameImage><DatabaseID>42</DatabaseID><Type>Screenshot - Gameplay</Type><Region>North America</Region><FileName>ffeeddcc-bbaa-9988-7766-554433221100.png</FileName></GameImage>
                        </LaunchBox>
                        """);
                    AddXml(zip, "Files.xml", """
                        <LaunchBox>
                          <File><Platform>Super Nintendo Entertainment System</Platform><FileName>Super Metroid (USA).sfc</FileName><GameName>Super Metroid</GameName></File>
                        </LaunchBox>
                        """);
                }

                Assert.Equal(1, LaunchBoxMetadataIndex.BuildFromArchive(archivePath, indexPath));
                Assert.Equal("42", Assert.Single(LaunchBoxMetadataIndex.Search(indexPath, "Metroid 3")).Id);
                var match = LaunchBoxMetadataIndex.FindExact(indexPath, "Super Metroid");
                Assert.NotNull(match);
                Assert.Equal("https://images.launchbox-app.com/00112233-4455-6677-8899-aabbccddeeff.jpg", match!.ImageUrl);
                var details = LaunchBoxMetadataIndex.Fetch(indexPath, match.Id);
                Assert.Equal("A space & time adventure.", details!.Description);
                Assert.Equal("https://images.launchbox-app.com/ffeeddcc-bbaa-9988-7766-554433221100.png",
                    Assert.Single(details.Screenshots).Url);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private static void CreateIndex(string path)
        {
            using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                    CREATE TABLE platforms (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
                    CREATE TABLE games (id INTEGER PRIMARY KEY, platform INTEGER NOT NULL, name TEXT NOT NULL, released TEXT, steam INTEGER, seq INTEGER NOT NULL);
                    CREATE TABLE details (block INTEGER PRIMARY KEY, data BLOB NOT NULL);
                    CREATE TABLE names (platform INTEGER NOT NULL, key TEXT NOT NULL, game INTEGER NOT NULL, alt INTEGER NOT NULL, PRIMARY KEY (platform, key, game));
                    CREATE TABLE regions (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
                    CREATE TABLE images (game INTEGER NOT NULL, kind INTEGER NOT NULL, region INTEGER NOT NULL, file BLOB NOT NULL);
                    CREATE TABLE files (platform INTEGER NOT NULL, file TEXT NOT NULL, key TEXT NOT NULL, PRIMARY KEY (platform, file));
                    INSERT INTO meta VALUES ('schema', '1');
                    INSERT INTO platforms VALUES (1, 'Super Nintendo Entertainment System');
                    INSERT INTO platforms VALUES (2, 'Windows');
                    INSERT INTO games VALUES (42, 1, 'Super Metroid', '1994', NULL, 1);
                    INSERT INTO games VALUES (43, 2, 'Super Metroid', '1994', NULL, 0);
                    INSERT INTO names VALUES (1, 'supermetroid', 42, 0);
                    INSERT INTO names VALUES (2, 'supermetroid', 43, 0);
                    INSERT INTO names VALUES (1, 'supermetroidclassic', 42, 1);
                    INSERT INTO regions VALUES (3, 'North America');
                    INSERT INTO images VALUES (42, 1, 3, $box);
                    INSERT INTO images VALUES (42, 5, 3, $screenshot);
                    """;
                command.Parameters.Add("$box", SqliteType.Blob).Value = PackedFile(1, "00112233445566778899aabbccddeeff");
                command.Parameters.Add("$screenshot", SqliteType.Blob).Value = PackedFile(0x82, "ffeeddccbbaa99887766554433221100");
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "INSERT INTO details VALUES (0, $data), (1, $data)";
                command.Parameters.Add("$data", SqliteType.Blob).Value = Compressed("""[{"o":"A PC port overview."},{"o":"A space adventure."}]""");
                command.ExecuteNonQuery();
            }
        }

        private static byte[] PackedFile(byte kind, string hex)
        {
            var bytes = new byte[17];
            bytes[0] = kind;
            Convert.FromHexString(hex).CopyTo(bytes, 1);
            return bytes;
        }

        private static byte[] Compressed(string json)
        {
            using var output = new MemoryStream();
            using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                var bytes = Encoding.UTF8.GetBytes(json);
                deflate.Write(bytes, 0, bytes.Length);
            }
            return output.ToArray();
        }

        private static void AddXml(ZipArchive zip, string name, string xml)
        {
            var entry = zip.CreateEntry(name);
            using var stream = entry.Open();
            XDocument.Parse(xml).Save(stream);
        }
    }
}
