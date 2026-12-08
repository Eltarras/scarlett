using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Steam's controller log (logs\controller.txt), read from a mark onwards. When a controller connects with a game in
    /// front, Steam writes "Queueing activation for controller: N app: APPID" as Steam Input takes it for that game:
    /// the sign Quick Resume waits for after reconnecting the controller to a resumed Steam game.
    /// </summary>
    internal sealed class SteamInputLog
    {
        private static readonly Regex Activation = new(@"Queueing activation for controller: \d+ app: (\d+)", RegexOptions.CultureInvariant);
        private readonly string _path;
        private long _mark;

        private SteamInputLog(string path, long mark) { _path = path; _mark = mark; }

        /// <summary>The log from its current end, or null when Steam or its log isn't found.</summary>
        public static SteamInputLog? Open()
        {
            if (Library.GameSources.SteamPath() is not { } steam) return null;
            var path = Path.Combine(steam, "logs", "controller.txt");
            return Length(path) is long length ? new SteamInputLog(path, length) : null;
        }

        /// <summary>
        /// Since the mark, Steam opened the controller or activated it for <paramref name="appId"/>: taken right before a
        /// game is unfrozen, the controller came back while the game was running, which is all Steam Input needs (after a
        /// short standby the controller returns about a second after wake, when Scarlett has already unfrozen the game).
        /// Moves the mark.
        /// </summary>
        public bool Reopened(string appId)
        {
            foreach (var line in ReadNew().Split('\n'))
            {
                if (line.Contains("PollState Changed from 0 to 1", StringComparison.Ordinal)) return true;
                if (Activation.Match(line) is { Success: true } m && m.Groups[1].Value == appId) return true;
            }
            return false;
        }

        public enum Outcome
        {
            /// <summary>Steam Input took the controller for the app.</summary>
            Took,
            /// <summary>The controller settled in Steam, but Steam Input took it for another app (<see cref="Result.App"/>).</summary>
            OtherApp,
            /// <summary>The controller settled in Steam with no activation at all.</summary>
            Settled,
            /// <summary>Steam was still opening and losing the controller when the time ran out.</summary>
            Unsettled,
        }

        public readonly record struct Result(Outcome Outcome, string? App = null);

        /// <summary>
        /// From the mark on, wait for Steam Input to take the controller for <paramref name="appId"/>, or for the controller
        /// to settle in Steam without that: open, with no further close, for <paramref name="quiet"/>. A reconnect doesn't
        /// show in Steam as one connect: the Ally's controller opened, failed and reopened a few times over about 6 s
        /// (2026-12-08), so silence soon after it says nothing. Gives up after <paramref name="limit"/>. Moves the mark.
        /// </summary>
        public async Task<Result> WaitForActivationAsync(string appId, TimeSpan quiet, TimeSpan limit)
        {
            var sw = Stopwatch.StartNew();
            string? other = null;
            bool open = false;
            var changed = TimeSpan.Zero;
            while (true)
            {
                foreach (var line in ReadNew().Split('\n'))
                {
                    if (Activation.Match(line) is { Success: true } m)
                    {
                        if (m.Groups[1].Value == appId) return new(Outcome.Took, appId);
                        other = m.Groups[1].Value;
                    }
                    else if (line.Contains("PollState Changed from 0 to 1", StringComparison.Ordinal)) { open = true; changed = sw.Elapsed; }
                    else if (line.Contains("Controller device closed", StringComparison.Ordinal)
                          || line.Contains("PollState Changed from 1 to 0", StringComparison.Ordinal)) { open = false; changed = sw.Elapsed; }
                }
                if (open && sw.Elapsed - changed >= quiet) return other != null ? new(Outcome.OtherApp, other) : new(Outcome.Settled);
                if (sw.Elapsed >= limit) return other != null ? new(Outcome.OtherApp, other) : new(Outcome.Unsettled);
                await Task.Delay(200);
            }
        }

        /// <summary>What Steam wrote since the mark. Steam starts a new file when the log grows large: then from its start.</summary>
        private string ReadNew()
        {
            try
            {
                using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < _mark) _mark = 0;
                if (fs.Length == _mark) return "";
                fs.Position = _mark;
                var bytes = new byte[fs.Length - _mark];
                int read = fs.Read(bytes, 0, bytes.Length);
                // Up to the last complete line: Steam may be halfway through writing one.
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
