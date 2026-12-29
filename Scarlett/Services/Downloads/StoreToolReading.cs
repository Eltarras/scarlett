using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Scarlett.Services.Downloads
{
    /// <summary>How far an install by the Store's tool is, from the states of Windows' install queue that it passes on.</summary>
    internal enum StoreToolStage { Starting, License, Downloading, Installing, Paused }

    /// <summary>
    /// Reads what Microsoft's <c>store</c> tool prints with <c>--format jsonl</c>: one JSON object a line, each with a type
    /// (message, result, item, progress, error, completed) and its data. A line that isn't one is passed over, as are types and
    /// states a later version adds. Without that switch the tool prints tables and ends with 0 even when it failed, so its
    /// text is never read. Free of WinUI and Windows so it can be tested on its own.
    /// </summary>
    internal sealed class StoreToolReading
    {
        /// <summary>At least one line was the tool's JSON. False: it is missing something, or too old to know the switch.</summary>
        public bool Understood { get; private set; }
        /// <summary>Windows has the install in its queue: from here on it goes on without the tool, and without Scarlett.</summary>
        public bool Begun { get; private set; }
        public StoreToolStage Stage { get; private set; }
        /// <summary>0..100.</summary>
        public double Percent { get; private set; }
        public long BytesDone { get; private set; }
        /// <summary>0 while it isn't known: until then Windows says one byte more than there is.</summary>
        public long BytesTotal { get; private set; }
        /// <summary>The tool's own verdict; null when it ended without one.</summary>
        public bool? Succeeded { get; private set; }
        /// <summary>There was nothing to update.</summary>
        public bool UpToDate { get; private set; }
        /// <summary>The item in Windows' queue was cancelled, in the Store or the Xbox app.</summary>
        public bool Canceled { get; private set; }
        public int? HResult { get; private set; }
        /// <summary>The tool's name for what went wrong ("product_not_found"), and its sentence, which is in English.</summary>
        public string? ErrorCode { get; private set; }
        public string? ErrorMessage { get; private set; }
        /// <summary>The products it found (<c>updates</c>, <c>show</c>), one element for each result or item line.</summary>
        public List<JsonElement> Results { get; } = new();

        /// <summary>Takes in one line. True when it said something about the install.</summary>
        public bool Read(string? line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart()[0] != '{') return false;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (Text(root, "type") is not { } type || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return false;
                Understood = true;
                switch (type)
                {
                    case "result" or "item":
                        Results.Add(data.Clone());
                        if (Text(data, "status") is { } status && status.Equals("Started", StringComparison.OrdinalIgnoreCase)) Begun = true;
                        return true;
                    case "progress":
                        Progress(data);
                        return true;
                    case "error":
                        ErrorCode = Text(data, "code") ?? ErrorCode;
                        ErrorMessage = Text(data, "message") ?? ErrorMessage;
                        HResult = Result(data) ?? HResult;
                        return true;
                    case "completed":
                        UpToDate = string.Equals(Text(data, "operationStatus"), "AlreadyUpToDate", StringComparison.OrdinalIgnoreCase);
                        Succeeded = string.Equals(Text(data, "status"), "succeeded", StringComparison.OrdinalIgnoreCase);
                        return true;
                    default:
                        return false;
                }
            }
            catch (JsonException) { return false; }
        }

        private void Progress(JsonElement data)
        {
            Begun = true;
            Percent = Math.Clamp(Number(data, "percentComplete") ?? Percent, 0, 100);
            BytesDone = Math.Max(0, (long)(Number(data, "bytesDownloaded") ?? BytesDone));
            long total = (long)(Number(data, "downloadSizeInBytes") ?? BytesTotal);
            BytesTotal = total > BytesDone + 1 || total == BytesDone ? total : 0;
            HResult = Result(data) ?? HResult;
            ErrorMessage = Text(data, "errorMessage") ?? ErrorMessage;
            string state = Text(data, "state") ?? "";
            if (state.StartsWith("Cancel", StringComparison.OrdinalIgnoreCase)) Canceled = true;
            Stage = state switch
            {
                "AcquiringLicense" => StoreToolStage.License,
                "Downloading" => StoreToolStage.Downloading,
                "Installing" or "RestoringData" or "Completed" => StoreToolStage.Installing,
                _ when state.StartsWith("Paused", StringComparison.Ordinal) => StoreToolStage.Paused,
                _ => StoreToolStage.Starting,
            };
        }

        /// <summary>A Windows error number, however it is written: a number, "0x80070070" or "-2147024784". 0 is none.</summary>
        private static int? Result(JsonElement data)
        {
            if (!data.TryGetProperty("hresult", out var value)) return null;
            long number = 0;
            if (value.ValueKind == JsonValueKind.Number) value.TryGetInt64(out number);
            else if (value.ValueKind == JsonValueKind.String && value.GetString() is { } text)
            {
                text = text.Trim();
                if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
                else long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
            }
            return number is 0 or < int.MinValue or > uint.MaxValue ? null : unchecked((int)number);
        }

        internal static string? Text(JsonElement data, string name) =>
            data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

        private static double? Number(JsonElement data, string name) =>
            data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) ? number : null;
    }
}
