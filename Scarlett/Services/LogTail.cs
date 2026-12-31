using System;
using System.IO;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>What another program writes into its log from a mark onwards, while that program keeps the file open.</summary>
    internal sealed class LogTail
    {
        private readonly string _path;
        private long _mark;

        private LogTail(string path, long mark) { _path = path; _mark = mark; }

        /// <summary>The log from its current end; one that isn't there yet from its start.</summary>
        public static LogTail FromEnd(string path) => new(path, Length(path) ?? 0);

        /// <summary>The same, or null when there is no such log.</summary>
        public static LogTail? FromEndOrNull(string path) => Length(path) is long length ? new LogTail(path, length) : null;

        /// <summary>The last <see cref="ReadNew"/> found the log started anew: the end of the one before it may be missing.</summary>
        public bool StartedAnew { get; private set; }

        /// <summary>What was written since the mark, which moves on. A log that got shorter was started anew: then from its start.</summary>
        public string ReadNew()
        {
            StartedAnew = false;
            try
            {
                using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < _mark) { _mark = 0; StartedAnew = true; }
                if (fs.Length == _mark) return "";
                fs.Position = _mark;
                var bytes = new byte[fs.Length - _mark];
                int read = fs.Read(bytes, 0, bytes.Length);
                // Up to the last complete line: the program may be halfway through writing one.
                int end = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, read - 1));
                if (end < 0) return "";
                _mark += end + 1;
                return Encoding.UTF8.GetString(bytes, 0, end + 1);
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        private static long? Length(string path)
        {
            try { return new FileInfo(path) is { Exists: true } f ? f.Length : null; }
            catch (Exception) { return null; }
        }
    }
}
