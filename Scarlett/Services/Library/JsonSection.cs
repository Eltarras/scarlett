using System;
using System.IO;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Takes one section out of another program's JSON file without reading the rest into anything: the other sections can
    /// be private (RecompLauncher keeps a proxy password beside its games). What comes before the section passes through a
    /// buffer that is wiped, unlooked at; what comes after it isn't read from the disk beyond that buffer.
    /// </summary>
    internal static class JsonSection
    {
        private const int FirstBuffer = 16 * 1024, LargestBuffer = 16 * 1024 * 1024;

        /// <summary>
        /// The object kept under <paramref name="name"/> at the top of the file, as it is written there. Throws
        /// <see cref="InvalidDataException"/> when there is none, or the file isn't JSON up to its end. The message never
        /// holds anything of the file: the JSON reader's own does, so it isn't passed on.
        /// </summary>
        internal static byte[] Read(Stream file, string name)
        {
            var buffer = new byte[FirstBuffer];
            var section = new MemoryStream();
            try { return Read(file, name, ref buffer, section); }
            catch (JsonException) { throw new InvalidDataException("not JSON as expected"); }
            finally { Array.Clear(buffer); }
        }

        private static byte[] Read(Stream file, string name, ref byte[] buffer, MemoryStream section)
        {
            int length = 0;
            bool named = false, inside = false;
            var state = new JsonReaderState();
            while (true)
            {
                int read = file.Read(buffer, length, buffer.Length - length);
                length += read;
                var reader = new Utf8JsonReader(buffer.AsSpan(0, length), isFinalBlock: read == 0, state);
                int from = 0; // where the section's part of this buffer begins
                while (reader.Read())
                {
                    if (inside)
                    {
                        if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.EndObject) continue;
                        section.Write(buffer, from, (int)reader.BytesConsumed - from);
                        return section.ToArray();
                    }
                    if (named)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject) throw new InvalidDataException($"its \"{name}\" isn't what it was");
                        inside = true;
                        from = (int)reader.TokenStartIndex;
                    }
                    else named = reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals(name);
                }
                if (read == 0) throw new InvalidDataException($"it has no \"{name}\"");

                int used = (int)reader.BytesConsumed;
                if (inside) section.Write(buffer, from, used - from);
                state = reader.CurrentState;
                length -= used;
                if (used == 0 && length == buffer.Length)
                {
                    // One value longer than the buffer.
                    if (buffer.Length >= LargestBuffer) throw new InvalidDataException("a value in it is too long");
                    var larger = new byte[buffer.Length * 2];
                    buffer.AsSpan(0, length).CopyTo(larger);
                    Array.Clear(buffer);
                    buffer = larger;
                }
                else buffer.AsSpan(used, length).CopyTo(buffer);
            }
        }
    }
}
