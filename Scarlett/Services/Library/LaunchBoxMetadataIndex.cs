using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Scarlett.Services.Library
{
    internal sealed record LaunchBoxMetadataResult(string Id, string Title, string Platform, string? ImageUrl);
    internal sealed record LaunchBoxArtworkResult(string Title, string Platform, string Kind, string Region, string ImageUrl);

    /// <summary>Reads the personal LaunchBox index format used by the local metadata prototype.</summary>
    internal static class LaunchBoxMetadataIndex
    {
        private const string ImageBase = "https://images.launchbox-app.com/";
        private const string ArchiveUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";
        private const int DetailsPerBlock = 64;
        private static readonly HttpClient DownloadClient = new() { Timeout = TimeSpan.FromMinutes(15) };
        private static readonly System.Threading.SemaphoreSlim UpdateGate = new(1, 1);

        public static async Task<long> DownloadAndBuildAsync(string indexPath, string archivePath)
        {
            await UpdateGate.WaitAsync().ConfigureAwait(false);
            string archivePart = archivePath + ".part";
            string indexPart = indexPath + ".part";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(archivePath)!);
                using (var response = await DownloadClient.GetAsync(ArchiveUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    await using var remote = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    await using var local = new FileStream(archivePart, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true);
                    await remote.CopyToAsync(local).ConfigureAwait(false);
                }

                long gameCount = await Task.Run(() => BuildFromArchive(archivePart, indexPart)).ConfigureAwait(false);
                if (gameCount == 0) throw new InvalidDataException("The LaunchBox archive contains no game records.");
                if (File.Exists(indexPath)) File.Replace(indexPart, indexPath, null);
                else File.Move(indexPart, indexPath);
                return gameCount;
            }
            finally
            {
                if (File.Exists(archivePart)) File.Delete(archivePart);
                if (File.Exists(indexPart)) File.Delete(indexPart);
                UpdateGate.Release();
            }
        }

        internal static long BuildFromArchive(string archivePath, string indexPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
            if (File.Exists(indexPath)) File.Delete(indexPath);
            using var archiveStream = File.OpenRead(archivePath);
            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read);
            var metadata = archive.GetEntry("Metadata.xml")
                ?? throw new InvalidDataException("Metadata.zip does not contain Metadata.xml.");

            var connectionString = new SqliteConnectionStringBuilder { DataSource = indexPath, Pooling = false }.ToString();
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using (var schema = connection.CreateCommand())
            {
                schema.CommandText = """
                    PRAGMA journal_mode = OFF;
                    PRAGMA synchronous = OFF;
                    CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                    CREATE TABLE platforms (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
                    CREATE TABLE games (id INTEGER PRIMARY KEY, platform INTEGER NOT NULL, name TEXT NOT NULL, released TEXT, steam INTEGER, seq INTEGER NOT NULL);
                    CREATE TABLE details (block INTEGER PRIMARY KEY, data BLOB NOT NULL);
                    CREATE TABLE names (platform INTEGER NOT NULL, key TEXT NOT NULL, game INTEGER NOT NULL, alt INTEGER NOT NULL, PRIMARY KEY (platform, key, game)) WITHOUT ROWID;
                    CREATE TABLE files (platform INTEGER NOT NULL, file TEXT NOT NULL, key TEXT NOT NULL, PRIMARY KEY (platform, file)) WITHOUT ROWID;
                    CREATE TABLE regions (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
                    CREATE TABLE images (game INTEGER NOT NULL, kind INTEGER NOT NULL, region INTEGER NOT NULL, file BLOB NOT NULL, PRIMARY KEY (game, kind, region, file)) WITHOUT ROWID;
                    """;
                schema.ExecuteNonQuery();
            }

            using var transaction = connection.BeginTransaction();
            using var writer = new IndexWriter(connection, transaction);
            ReadRecords(metadata, (kind, fields) => writer.Record(kind, fields));
            if (archive.GetEntry("Files.xml") is { } files)
                ReadRecords(files, (kind, fields) => writer.RecordFile(kind, fields));
            long gameCount = writer.Finish();

            using (var meta = connection.CreateCommand())
            {
                meta.Transaction = transaction;
                meta.CommandText = "INSERT INTO meta (key, value) VALUES ('schema', '1'), ('games', $games)";
                meta.Parameters.AddWithValue("$games", gameCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                meta.ExecuteNonQuery();
            }
            transaction.Commit();
            connection.Close();
            return gameCount;
        }

        private static void ReadRecords(ZipArchiveEntry entry, Action<string, Dictionary<string, string>> visit)
        {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true,
            });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1) continue;
                string kind = reader.LocalName;
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                using (var record = reader.ReadSubtree())
                {
                    var element = XElement.Load(record, LoadOptions.None);
                    foreach (var field in element.Elements()) fields[field.Name.LocalName] = field.Value.Trim();
                }
                visit(kind, fields);
            }
        }

        private sealed class IndexWriter : IDisposable
        {
            private readonly SqliteConnection _connection;
            private readonly SqliteTransaction _transaction;
            private readonly Dictionary<string, long> _platforms = new(StringComparer.Ordinal);
            private readonly Dictionary<string, long> _regions = new(StringComparer.Ordinal);
            private readonly Dictionary<long, long> _gamePlatforms = new();
            private readonly HashSet<(long Game, int Kind, string Slot)> _keptImages = new();
            private readonly Dictionary<long, int> _screenshots = new();
            private readonly List<DetailRow> _details = new(DetailsPerBlock);
            private long _gameCount;

            private readonly SqliteCommand _insertGame;
            private readonly SqliteCommand _insertName;
            private readonly SqliteCommand _insertImage;
            private readonly SqliteCommand _insertFile;

            public IndexWriter(SqliteConnection connection, SqliteTransaction transaction)
            {
                _connection = connection;
                _transaction = transaction;
                _insertGame = Command("INSERT OR IGNORE INTO games (id, platform, name, released, steam, seq) VALUES ($id, $platform, $name, $released, $steam, $seq)",
                    "$id", "$platform", "$name", "$released", "$steam", "$seq");
                _insertName = Command("INSERT OR IGNORE INTO names (platform, key, game, alt) VALUES ($platform, $key, $game, $alt)",
                    "$platform", "$key", "$game", "$alt");
                _insertImage = Command("INSERT OR IGNORE INTO images (game, kind, region, file) VALUES ($game, $kind, $region, $file)",
                    "$game", "$kind", "$region", "$file");
                _insertFile = Command("INSERT OR IGNORE INTO files (platform, file, key) VALUES ($platform, $file, $key)",
                    "$platform", "$file", "$key");
            }

            public void Record(string kind, Dictionary<string, string> fields)
            {
                switch (kind)
                {
                    case "Game": AddGame(fields); break;
                    case "GameAlternateName": AddAlternate(fields); break;
                    case "GameImage": AddImage(fields); break;
                }
            }

            public void RecordFile(string kind, Dictionary<string, string> fields)
            {
                if (kind != "File" || !fields.TryGetValue("Platform", out var platformName)
                    || !fields.TryGetValue("FileName", out var filename)
                    || !fields.TryGetValue("GameName", out var gameName)) return;
                string file = StripExtension(filename).ToLowerInvariant();
                string key = Normalize(gameName);
                if (file.Length == 0 || key.Length == 0) return;
                _insertFile.Parameters["$platform"].Value = Platform(platformName);
                _insertFile.Parameters["$file"].Value = file;
                _insertFile.Parameters["$key"].Value = key;
                _insertFile.ExecuteNonQuery();
            }

            public long Finish()
            {
                FlushDetails();
                return _gameCount;
            }

            private void AddGame(Dictionary<string, string> fields)
            {
                if (!TryLong(fields, "DatabaseID", out long id)
                    || !Text(fields, "Name", out var name)
                    || !Text(fields, "Platform", out var platformName)) return;
                long platform = Platform(platformName);
                string? released = Text(fields, "ReleaseDate", out var date) && date.Length >= 10 ? date[..10]
                    : Text(fields, "ReleaseYear", out var year) && year.Length == 4 ? year : null;
                object steam = TryLong(fields, "SteamAppId", out long steamId) && steamId > 0 ? steamId : DBNull.Value;
                long sequence = _gameCount;

                _insertGame.Parameters["$id"].Value = id;
                _insertGame.Parameters["$platform"].Value = platform;
                _insertGame.Parameters["$name"].Value = name;
                _insertGame.Parameters["$released"].Value = (object?)released ?? DBNull.Value;
                _insertGame.Parameters["$steam"].Value = steam;
                _insertGame.Parameters["$seq"].Value = sequence;
                if (_insertGame.ExecuteNonQuery() == 0) return;

                _gamePlatforms[id] = platform;
                AddName(platform, name, id, alt: false);
                _details.Add(new DetailRow
                {
                    Overview = Optional(fields, "Overview"),
                    Developer = Optional(fields, "Developer"),
                    Publisher = Optional(fields, "Publisher"),
                    Genres = Optional(fields, "Genres"),
                    MaxPlayers = TryLong(fields, "MaxPlayers", out var players) && players > 0 ? players : null,
                    Cooperative = fields.TryGetValue("Cooperative", out var cooperative) && cooperative == "true",
                    Rating = double.TryParse(Optional(fields, "CommunityRating"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var rating) && rating is >= 0 and <= 5 ? rating : null,
                    Votes = TryLong(fields, "CommunityRatingCount", out var votes) && votes > 0 ? votes : null,
                });
                _gameCount++;
                if (_details.Count == DetailsPerBlock) FlushDetails();
            }

            private void AddAlternate(Dictionary<string, string> fields)
            {
                if (!TryLong(fields, "DatabaseID", out long game) || !Text(fields, "AlternateName", out var name)
                    || !_gamePlatforms.TryGetValue(game, out long platform)) return;
                AddName(platform, name, game, alt: true);
            }

            private void AddImage(Dictionary<string, string> fields)
            {
                if (!TryLong(fields, "DatabaseID", out long game) || !Text(fields, "FileName", out var filename)
                    || !Text(fields, "Type", out var type) || !_gamePlatforms.ContainsKey(game)) return;
                int imageKind = type switch
                {
                    "Box - Front" => 1,
                    "Box - Front - Reconstructed" => 2,
                    "Fanart - Background" => 3,
                    "Square" => 4,
                    "Screenshot - Gameplay" => 5,
                    "Clear Logo" => 6,
                    _ => 0,
                };
                if (imageKind == 0) return;
                string regionName = Optional(fields, "Region") ?? "";
                string slot;
                if (imageKind == 5)
                {
                    int count = _screenshots.GetValueOrDefault(game);
                    if (count >= 8) return;
                    _screenshots[game] = count + 1;
                    slot = filename;
                }
                else slot = imageKind is 1 or 2 or 6 ? regionName : "";
                if (!_keptImages.Add((game, imageKind, slot))) return;
                long region = Region(regionName);
                _insertImage.Parameters["$game"].Value = game;
                _insertImage.Parameters["$kind"].Value = imageKind;
                _insertImage.Parameters["$region"].Value = region;
                _insertImage.Parameters["$file"].Value = PackImageName(filename);
                _insertImage.ExecuteNonQuery();
            }

            private void AddName(long platform, string name, long game, bool alt)
            {
                string key = Normalize(name);
                if (key.Length == 0) return;
                _insertName.Parameters["$platform"].Value = platform;
                _insertName.Parameters["$key"].Value = key;
                _insertName.Parameters["$game"].Value = game;
                _insertName.Parameters["$alt"].Value = alt ? 1 : 0;
                _insertName.ExecuteNonQuery();
            }

            private long Platform(string name)
            {
                if (_platforms.TryGetValue(name, out long id)) return id;
                id = _platforms.Count + 1;
                using var command = Command("INSERT INTO platforms (id, name) VALUES ($id, $name)", "$id", "$name");
                command.Parameters["$id"].Value = id;
                command.Parameters["$name"].Value = name;
                command.ExecuteNonQuery();
                _platforms.Add(name, id);
                return id;
            }

            private long Region(string name)
            {
                if (name.Length == 0) return 0;
                if (_regions.TryGetValue(name, out long id)) return id;
                id = _regions.Count + 1;
                using var command = Command("INSERT INTO regions (id, name) VALUES ($id, $name)", "$id", "$name");
                command.Parameters["$id"].Value = id;
                command.Parameters["$name"].Value = name;
                command.ExecuteNonQuery();
                _regions.Add(name, id);
                return id;
            }

            private void FlushDetails()
            {
                if (_details.Count == 0) return;
                long block = (_gameCount - _details.Count) / DetailsPerBlock;
                byte[] json = JsonSerializer.SerializeToUtf8Bytes(_details);
                using var compressed = new MemoryStream();
                using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                    deflate.Write(json, 0, json.Length);
                using var command = Command("INSERT INTO details (block, data) VALUES ($block, $data)", "$block", "$data");
                command.Parameters["$block"].Value = block;
                command.Parameters["$data"].Value = compressed.ToArray();
                command.ExecuteNonQuery();
                _details.Clear();
            }

            private SqliteCommand Command(string sql, params string[] parameters)
            {
                var command = _connection.CreateCommand();
                command.Transaction = _transaction;
                command.CommandText = sql;
                foreach (string parameter in parameters) command.Parameters.Add(new SqliteParameter { ParameterName = parameter });
                return command;
            }

            public void Dispose()
            {
                _insertGame.Dispose();
                _insertName.Dispose();
                _insertImage.Dispose();
                _insertFile.Dispose();
            }
        }

        private sealed class DetailRow
        {
            [JsonPropertyName("o"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Overview { get; set; }
            [JsonPropertyName("d"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Developer { get; set; }
            [JsonPropertyName("p"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Publisher { get; set; }
            [JsonPropertyName("g"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Genres { get; set; }
            [JsonPropertyName("m"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? MaxPlayers { get; set; }
            [JsonPropertyName("c"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Cooperative { get; set; }
            [JsonPropertyName("r"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Rating { get; set; }
            [JsonPropertyName("v"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Votes { get; set; }
        }

        private static bool TryLong(Dictionary<string, string> fields, string key, out long value)
        {
            if (fields.TryGetValue(key, out string? text)
                && long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value))
                return true;
            value = 0;
            return false;
        }

        private static bool Text(Dictionary<string, string> fields, string key, out string value)
        {
            if (fields.TryGetValue(key, out string? found) && !string.IsNullOrWhiteSpace(found))
            {
                value = found.Trim();
                return true;
            }
            value = "";
            return false;
        }

        private static string? Optional(Dictionary<string, string> fields, string key) =>
            Text(fields, key, out string value) ? value : null;

        private static string StripExtension(string value)
        {
            int slash = Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\'));
            int dot = value.LastIndexOf('.');
            return dot > slash ? value[..dot] : value;
        }

        private static byte[] PackImageName(string filename)
        {
            string value = filename;
            bool r2 = value.StartsWith("r2_", StringComparison.Ordinal);
            if (r2) value = value[3..];
            int dot = value.LastIndexOf('.');
            string extension = dot >= 0 ? value[(dot + 1)..] : "";
            int extensionCode = extension switch { "jpg" => 1, "png" => 2, "jpeg" => 3, "webp" => 4, _ => 0 };
            string uuid = dot >= 0 ? value[..dot] : "";
            if (extensionCode != 0 && uuid.Length == 36 && Guid.TryParseExact(uuid, "D", out _)
                && uuid == uuid.ToLowerInvariant())
            {
                byte[] packed = new byte[17];
                packed[0] = (byte)(extensionCode | (r2 ? 0x80 : 0));
                string hex = uuid.Replace("-", "", StringComparison.Ordinal);
                for (int i = 0; i < 16; i++) packed[i + 1] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                return packed;
            }
            byte[] name = Encoding.UTF8.GetBytes(filename);
            byte[] raw = new byte[name.Length + 1];
            Buffer.BlockCopy(name, 0, raw, 1, name.Length);
            return raw;
        }

        public static LaunchBoxMetadataResult? FindExact(string path, string title, string? platformId)
        {
            string key = Normalize(title);
            if (key.Length == 0 || !File.Exists(path)) return null;

            using var connection = Open(path);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT g.id, g.name, p.name,
                    (SELECT i.file FROM images i
                     LEFT JOIN regions r ON r.id = i.region
                     WHERE i.game = g.id AND i.kind IN (1, 2, 4, 3)
                     ORDER BY CASE i.kind WHEN 1 THEN 0 WHEN 2 THEN 1 WHEN 4 THEN 2 ELSE 3 END,
                              CASE r.name WHEN 'North America' THEN 0 WHEN 'World' THEN 1 WHEN '' THEN 2
                                          WHEN 'Europe' THEN 3 WHEN 'Japan' THEN 4 ELSE 5 END
                     LIMIT 1)
                FROM names n
                JOIN games g ON g.id = n.game
                JOIN platforms p ON p.id = g.platform
                WHERE n.key = $key AND n.alt = 0
                ORDER BY g.id
                """;
            command.Parameters.AddWithValue("$key", key);

            using var reader = command.ExecuteReader();
            var matches = new List<LaunchBoxMetadataResult>();
            while (reader.Read())
            {
                string candidateTitle = reader.GetString(1);
                if (!string.Equals(Normalize(candidateTitle), key, StringComparison.Ordinal)) continue;
                string? image = reader.IsDBNull(3) ? null : ImageUrl(UnpackImageName((byte[])reader[3]));
                matches.Add(new LaunchBoxMetadataResult(reader.GetInt64(0).ToString(), candidateTitle, reader.GetString(2), image));
            }

            var expectedPlatforms = PlatformNames(platformId);
            if (expectedPlatforms.Length > 0)
            {
                var platformMatches = matches
                    .Where(match => expectedPlatforms.Select(Normalize).Contains(Normalize(match.Platform), StringComparer.Ordinal))
                    .ToList();
                return platformMatches.Count == 1 ? platformMatches[0] : null;
            }
            return matches.Count == 1 ? matches[0] : null;
        }

        public static IReadOnlyList<LaunchBoxMetadataResult> Search(string path, string query, int limit = 20)
        {
            string key = Normalize(query);
            if (key.Length == 0 || !File.Exists(path)) return Array.Empty<LaunchBoxMetadataResult>();

            using var connection = Open(path);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT DISTINCT g.id, g.name, p.name,
                    (SELECT i.file FROM images i
                     LEFT JOIN regions r ON r.id = i.region
                     WHERE i.game = g.id AND i.kind IN (1, 2, 4, 3)
                     ORDER BY CASE i.kind WHEN 1 THEN 0 WHEN 2 THEN 1 WHEN 4 THEN 2 ELSE 3 END,
                              CASE r.name WHEN 'North America' THEN 0 WHEN 'World' THEN 1 WHEN '' THEN 2
                                          WHEN 'Europe' THEN 3 WHEN 'Japan' THEN 4 ELSE 5 END
                     LIMIT 1)
                FROM names n
                JOIN games g ON g.id = n.game
                JOIN platforms p ON p.id = g.platform
                WHERE n.key = $key
                   OR (n.key > $key AND n.key < $upper)
                   OR instr(n.key, $key) > 0
                ORDER BY CASE WHEN n.key = $key THEN 0 WHEN n.key < $upper THEN 1 ELSE 2 END,
                         length(n.key), n.alt, g.name COLLATE NOCASE
                LIMIT $limit
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$upper", key + char.ConvertFromUtf32(0x10FFFF));
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100));

            using var reader = command.ExecuteReader();
            var results = new List<LaunchBoxMetadataResult>();
            while (reader.Read())
            {
                string? image = reader.IsDBNull(3) ? null : ImageUrl(UnpackImageName((byte[])reader[3]));
                results.Add(new LaunchBoxMetadataResult(reader.GetInt64(0).ToString(), reader.GetString(1), reader.GetString(2), image));
            }
            return results;
        }

        public static GameDetails? Fetch(string path, string id)
        {
            if (!long.TryParse(id, out long gameId) || !File.Exists(path)) return null;

            using var connection = Open(path);
            long sequence;
            string title;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT g.seq, g.name
                    FROM games g
                    WHERE g.id = $id
                    """;
                command.Parameters.AddWithValue("$id", gameId);
                using var reader = command.ExecuteReader();
                if (!reader.Read()) return null;
                sequence = reader.GetInt64(0);
                title = reader.GetString(1);
            }

            string? description = ReadDescription(connection, sequence);
            var screenshots = ReadScreenshots(connection, gameId);
            return new GameDetails
            {
                Source = GameMetadata.LaunchBoxSource,
                Id = id,
                Title = title,
                Description = GameMetadata.HtmlToText(description) ?? (string.IsNullOrWhiteSpace(description) ? null : description.Trim()),
                Screenshots = screenshots,
                Fetched = DateTime.UtcNow,
            };
        }

        public static IReadOnlyList<LaunchBoxArtworkResult> SearchArtwork(string path, string query, int[] kinds, int limit = 80)
        {
            string key = Normalize(query);
            if (key.Length == 0 || !File.Exists(path) || kinds.Length == 0) return Array.Empty<LaunchBoxArtworkResult>();

            using var connection = Open(path);
            using var command = connection.CreateCommand();
            string kindList = string.Join(",", kinds);
            command.CommandText = $"""
                SELECT DISTINCT g.name, p.name, i.kind, coalesce(r.name, ''), i.file
                FROM names n
                JOIN games g ON g.id = n.game
                JOIN platforms p ON p.id = g.platform
                JOIN images i ON i.game = g.id AND i.kind IN ({kindList})
                LEFT JOIN regions r ON r.id = i.region
                WHERE n.key = $key
                   OR (n.key > $key AND n.key < $upper)
                   OR instr(n.key, $key) > 0
                ORDER BY CASE WHEN n.key = $key THEN 0 WHEN n.key < $upper THEN 1 ELSE 2 END,
                         length(n.key), n.alt, g.name COLLATE NOCASE,
                         CASE r.name WHEN 'North America' THEN 0 WHEN 'World' THEN 1 WHEN '' THEN 2
                                     WHEN 'Europe' THEN 3 WHEN 'Japan' THEN 4 ELSE 5 END,
                         i.kind, i.file
                LIMIT $limit
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$upper", key + char.ConvertFromUtf32(0x10FFFF));
            command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

            using var reader = command.ExecuteReader();
            var results = new List<LaunchBoxArtworkResult>();
            while (reader.Read())
            {
                string kind = reader.GetInt64(2) switch
                {
                    1 => "Box front",
                    2 => "Reconstructed box front",
                    3 => "Background",
                    4 => "Square art",
                    6 => "Clear logo",
                    _ => "Artwork",
                };
                string url = ImageUrl(UnpackImageName((byte[])reader[4]));
                results.Add(new LaunchBoxArtworkResult(reader.GetString(0), reader.GetString(1), kind, reader.GetString(3), url));
            }
            return results;
        }

        private static SqliteConnection Open(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            try
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT value FROM meta WHERE key = 'schema'";
                if (command.ExecuteScalar() is not string { } version || version != "1")
                    throw new InvalidDataException("The selected LaunchBox index has an unsupported schema.");
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        private static string? ReadDescription(SqliteConnection connection, long sequence)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT data FROM details WHERE block = $block";
            command.Parameters.AddWithValue("$block", sequence / DetailsPerBlock);
            if (command.ExecuteScalar() is not byte[] compressed) return null;

            using var input = new MemoryStream(compressed);
            using var inflater = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflater.CopyTo(output);
            using var json = JsonDocument.Parse(output.ToArray());
            var details = json.RootElement;
            int slot = (int)(sequence % DetailsPerBlock);
            if (details.ValueKind != JsonValueKind.Array || slot >= details.GetArrayLength()) return null;
            var detail = details[slot];
            return detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("o", out var overview)
                && overview.ValueKind == JsonValueKind.String ? overview.GetString() : null;
        }

        private static List<MetadataMedia> ReadScreenshots(SqliteConnection connection, long gameId)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT i.file
                FROM images i
                LEFT JOIN regions r ON r.id = i.region
                WHERE i.game = $game AND i.kind = 5
                ORDER BY CASE r.name WHEN 'North America' THEN 0 WHEN 'World' THEN 1 WHEN '' THEN 2 ELSE 3 END,
                         i.file
                LIMIT 8
                """;
            command.Parameters.AddWithValue("$game", gameId);
            using var reader = command.ExecuteReader();
            var results = new List<MetadataMedia>();
            while (reader.Read())
            {
                string url = ImageUrl(UnpackImageName((byte[])reader[0]));
                results.Add(new MetadataMedia(url, url));
            }
            return results;
        }

        private static string Normalize(string value)
        {
            var result = new StringBuilder(value.Length);
            foreach (char character in value)
                if (char.IsLetterOrDigit(character)) result.Append(char.ToLowerInvariant(character));
            return result.ToString();
        }

        private static string[] PlatformNames(string? platformId) => platformId?.ToLowerInvariant() switch
        {
            "nes" => new[] { "Nintendo Entertainment System", "Nintendo Famicom", "Famicom Disk System" },
            "snes" => new[] { "Super Nintendo Entertainment System", "Super Famicom" },
            "n64" => new[] { "Nintendo 64" },
            "gb" => new[] { "Nintendo Game Boy" },
            "gbc" => new[] { "Nintendo Game Boy Color" },
            "gba" => new[] { "Nintendo Game Boy Advance" },
            "nds" => new[] { "Nintendo DS" },
            "n3ds" => new[] { "Nintendo 3DS" },
            "gc" => new[] { "Nintendo GameCube", "Nintendo Game Cube" },
            "wii" => new[] { "Nintendo Wii" },
            "wiiu" => new[] { "Nintendo Wii U" },
            "switch" => new[] { "Nintendo Switch" },
            "psx" => new[] { "Sony Playstation", "Sony PlayStation" },
            "ps2" => new[] { "Sony Playstation 2", "Sony PlayStation 2" },
            "ps3" => new[] { "Sony Playstation 3", "Sony PlayStation 3" },
            "psp" => new[] { "Sony PSP", "Sony Playstation Portable", "Sony PlayStation Portable" },
            "genesis" => new[] { "Sega Genesis", "Sega Mega Drive" },
            "mastersystem" => new[] { "Sega Master System" },
            "gamegear" => new[] { "Sega Game Gear" },
            "sega32x" => new[] { "Sega 32X" },
            "segacd" => new[] { "Sega CD", "Sega Mega-CD" },
            "saturn" => new[] { "Sega Saturn" },
            "dreamcast" => new[] { "Sega Dreamcast" },
            "xbox" => new[] { "Microsoft Xbox" },
            "xbox360" => new[] { "Microsoft Xbox 360" },
            "arcade" => new[] { "Arcade", "MAME" },
            "neogeo" => new[] { "SNK Neo Geo" },
            "pcengine" => new[] { "NEC PC Engine", "NEC TurboGrafx-16" },
            "pcenginecd" => new[] { "NEC PC Engine CD", "NEC TurboGrafx-CD" },
            "atari2600" => new[] { "Atari 2600" },
            "atari7800" => new[] { "Atari 7800" },
            "atarilynx" => new[] { "Atari Lynx" },
            "ngp" => new[] { "SNK Neo Geo Pocket", "SNK Neo Geo Pocket Color" },
            "wonderswan" => new[] { "Bandai WonderSwan", "Bandai WonderSwan Color" },
            "virtualboy" => new[] { "Nintendo Virtual Boy" },
            "3do" => new[] { "3DO Interactive Multiplayer", "The 3DO Company 3DO" },
            _ => Array.Empty<string>(),
        };

        private static string UnpackImageName(byte[] value)
        {
            if (value.Length == 0) throw new InvalidDataException("The LaunchBox index contains an empty image reference.");
            byte code = value[0];
            if (code == 0) return Encoding.UTF8.GetString(value, 1, value.Length - 1);
            if (value.Length != 17) throw new InvalidDataException("The LaunchBox index contains an invalid packed image reference.");

            bool r2 = (code & 0x80) != 0;
            string extension = (code & 0x7F) switch
            {
                1 => "jpg",
                2 => "png",
                3 => "jpeg",
                4 => "webp",
                _ => throw new InvalidDataException("The LaunchBox index contains an unknown image type."),
            };
            string hex = Convert.ToHexString(value.AsSpan(1)).ToLowerInvariant();
            string uuid = $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
            return (r2 ? "r2_" : "") + uuid + "." + extension;
        }

        private static string ImageUrl(string file) => ImageBase + Uri.EscapeDataString(file);
    }
}
