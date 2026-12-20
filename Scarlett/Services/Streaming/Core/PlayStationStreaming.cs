using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Scarlett.Services.Streaming
{
    /// <summary>What a PlayStation answering a search says of itself.</summary>
    public enum PlayStationState { Unknown, Ready, Standby }

    /// <summary>A PS4 or PS5 found on the network: its address, state, name and the game it is running, if any.</summary>
    public sealed record PlayStationHost(string Address, PlayStationState State, string? HostId, string? HostName, bool Ps5,
        string? RunningTitleId, string? RunningTitleName);

    /// <summary>
    /// A console the player registered in chiaki-ng, as Scarlett keeps it: chiaki-ng's nickname for it (what its
    /// <c>stream</c> command takes), the address it was last found at, whether it is a PS5, and the games seen running on
    /// it (Scarlett's own record: PlayStation keeps no list of installed games on the network).
    /// </summary>
    public sealed class PlayStationConsole
    {
        public string Nickname { get; set; } = "";
        public string Address { get; set; } = "";
        public string? HostId { get; set; }
        public bool Ps5 { get; set; } = true;
        public List<string> SeenTitles { get; set; } = new();
    }

    /// <summary>
    /// PlayStation remote play, through chiaki-ng (github.com/streetpea/chiaki-ng, AGPL-3.0), which Scarlett downloads and
    /// runs as a separate program. Finding consoles on the network is Scarlett's own: a PlayStation answers a short text
    /// message sent to every device on the network (UDP 987 for a PS4, 9302 for a PS5) with its state and what it runs.
    /// </summary>
    public static class PlayStationRemote
    {
        public const int Ps4Port = 987, Ps5Port = 9302;
        public const string Ps4Protocol = "00020020", Ps5Protocol = "00030010";

        /// <summary>The search a console answers.</summary>
        public static byte[] Search(bool ps5) =>
            Encoding.ASCII.GetBytes($"SRCH * HTTP/1.1\ndevice-discovery-protocol-version:{(ps5 ? Ps5Protocol : Ps4Protocol)}\n");

        /// <summary>
        /// A console's answer: a status line ("HTTP/1.1 200 Ok" when it is on, "HTTP/1.1 620 Server Standby" in rest mode)
        /// and "key:value" lines. Null for anything else.
        /// </summary>
        public static PlayStationHost? ParseReply(string text, string address)
        {
            var lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.1 ", StringComparison.Ordinal)) return null;
            var status = lines[0].Split(' ', 3);
            if (status.Length < 2) return null;
            var state = status[1] switch { "200" => PlayStationState.Ready, "620" => PlayStationState.Standby, _ => PlayStationState.Unknown };
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                int colon = line.IndexOf(':');
                if (colon > 0) values[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            string? Get(string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
            bool ps5 = string.Equals(Get("host-type"), "PS5", StringComparison.OrdinalIgnoreCase)
                       || Get("device-discovery-protocol-version") == Ps5Protocol;
            return new PlayStationHost(address, state, Get("host-id"), Get("host-name"), ps5, Get("running-app-titleid"), Get("running-app-name"));
        }

        /// <summary>The nicknames chiaki-ng's <c>list</c> command prints ("Host: PS5-123 ").</summary>
        public static IReadOnlyList<string> ParseList(string output) => output.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("Host:", StringComparison.Ordinal))
            .Select(l => l["Host:".Length..].Trim())
            .Where(n => n.Length > 0)
            .Distinct()
            .ToArray();

        /// <summary>
        /// chiaki-ng's arguments to stream from a registered console: <c>stream &lt;nickname&gt; &lt;address&gt;</c>, full
        /// screen, closing when the stream ends so Scarlett's return to Home follows; DualSense haptics with a PS5.
        /// </summary>
        public static string StreamArguments(PlayStationConsole console, bool dualSense) =>
            $"stream {XboxWebPlayer.Quote(console.Nickname)} {XboxWebPlayer.Quote(console.Address)} --fullscreen --exit-app-on-stream-exit"
            + (dualSense && console.Ps5 ? " --dualsense" : "");

        /// <summary>
        /// Notes the game a console is running in its record (newest first, at most <paramref name="keep"/>): what makes a
        /// game "on" that console for <see cref="Routes"/>. True when the record changed.
        /// </summary>
        public static bool NoteRunning(PlayStationConsole console, PlayStationHost found, int keep = 200)
        {
            if (found.RunningTitleName is not { Length: > 0 } name) return false;
            int at = console.SeenTitles.FindIndex(t => StreamNames.Same(t, name));
            if (at == 0) return false;
            if (at > 0) console.SeenTitles.RemoveAt(at);
            console.SeenTitles.Insert(0, name);
            if (console.SeenTitles.Count > keep) console.SeenTitles.RemoveRange(keep, console.SeenTitles.Count - keep);
            return true;
        }

        /// <summary>
        /// Each registered console's route for a title. Seen running on it, and the console is on now: detected. Otherwise,
        /// for any game, worth trying: chiaki-ng connects to the console's Home (a console in rest mode may need waking
        /// first, which chiaki-ng's own window does).
        /// </summary>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, IReadOnlyList<PlayStationConsole> consoles,
            IReadOnlyList<PlayStationHost> found, bool enabled)
        {
            if (!enabled || !title.IsGame) yield break;
            foreach (var console in consoles)
            {
                var here = found.FirstOrDefault(h => (console.HostId != null && h.HostId == console.HostId) || h.Address == console.Address);
                bool seen = console.SeenTitles.Any(t => StreamNames.Same(t, title.Name));
                bool ready = here?.State == PlayStationState.Ready;
                yield return new StreamRoute(PlayRoute.PlayStation, console.Nickname, console.Nickname,
                    seen && ready ? RouteReach.Detected : RouteReach.Attemptable, null);
            }
        }
    }
}
