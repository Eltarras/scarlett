using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Scarlett.Services.Reports
{
    /// <summary>What a problem report is about: the player's pick on the first page of Report a problem.</summary>
    internal enum ProblemCategory { Crash, Controls, Power, Library, Display, Other }

    /// <summary>
    /// The facts about this install a report carries, read on the device (ReportFactsReader) and kept free of anything
    /// personal: no account, no token, no path. Written in English whatever Scarlett's language, for the team to read.
    /// </summary>
    /// <param name="Version">Scarlett's version, "0.2.8.0".</param>
    /// <param name="Channel">The update channel, "Stable" or "Experimental".</param>
    /// <param name="Device">The hardware, as recognised and as Windows names it: "ROG Xbox Ally X (RC73XA)".</param>
    /// <param name="Profile">The device profile chosen in Scarlett.</param>
    /// <param name="Windows">Windows' version and build: "10.0.26100.4652 (24H2)".</param>
    /// <param name="Control">Who is in control of performance: "Scarlett", or the device's own app.</param>
    /// <param name="Power">The power way on battery and plugged in.</param>
    /// <param name="Language">Scarlett's language.</param>
    internal sealed record ReportFacts(string Version, string Channel, string Device, string Profile, string Windows,
        string Control, string Power, string Language);

    /// <summary>
    /// A problem report as it is shown before Send and sent: the category, the player's line, the facts, and the end of
    /// the log, scrubbed (<see cref="ReportScrubber"/>) and capped. <see cref="Text"/> is the whole report as the team gets
    /// it, the file attached to the post; <see cref="ToJson"/> is the request, which repeats the short fields for the post.
    /// </summary>
    internal sealed class ProblemReport
    {
        /// <summary>At most this many of the log's last lines go with a report.</summary>
        internal const int MaxLogLines = 2000;
        /// <summary>And at most this many bytes of them (UTF-8): the upload service refuses a request much over it.</summary>
        internal const int MaxLogBytes = 512 * 1024;
        /// <summary>How much of the player's text the post shows, in characters: the upload service refuses a longer line.</summary>
        internal const int MaxLineLength = 200;
        /// <summary>How much of it the report itself carries. Far more than anyone types; a pasted file is cut.</summary>
        internal const int MaxSaidLength = 4000;
        /// <summary>A single log line longer than this is cut, so one huge line can't push the rest out.</summary>
        internal const int MaxLogLineLength = 4000;

        private ProblemReport(ProblemCategory category, string line, ReportFacts facts, string text, int logLines, int logBytes)
        {
            Category = category;
            Line = line;
            Facts = facts;
            Text = text;
            LogLines = logLines;
            LogBytes = logBytes;
        }

        public ProblemCategory Category { get; }
        /// <summary>The start of the player's text, scrubbed, for the post; empty when they added none. <see cref="Text"/> has all of it.</summary>
        public string Line { get; }
        public ReportFacts Facts { get; }
        /// <summary>The whole report, exactly as it is sent.</summary>
        public string Text { get; }
        /// <summary>How many log lines it carries.</summary>
        public int LogLines { get; }
        /// <summary>How many bytes those lines take (UTF-8).</summary>
        public int LogBytes { get; }

        /// <summary>The category as the upload service names it.</summary>
        internal static string WireId(ProblemCategory category) => category switch
        {
            ProblemCategory.Crash => "crash",
            ProblemCategory.Controls => "controls",
            ProblemCategory.Power => "power",
            ProblemCategory.Library => "library",
            ProblemCategory.Display => "display",
            _ => "other",
        };

        /// <summary>The category in the report's own words (English, for the team).</summary>
        internal static string EnglishName(ProblemCategory category) => category switch
        {
            ProblemCategory.Crash => "Crash",
            ProblemCategory.Controls => "Controls",
            ProblemCategory.Power => "Power and battery",
            ProblemCategory.Library => "Library and store",
            ProblemCategory.Display => "Display",
            _ => "Other",
        };

        /// <summary>
        /// The report for this category and the player's text, with the end of <paramref name="log"/> (oldest line first), everything in
        /// it passed through <paramref name="scrubber"/>.
        /// </summary>
        internal static ProblemReport Build(ProblemCategory category, string? line, ReportFacts facts, IReadOnlyList<string> log,
            ReportScrubber scrubber, DateTime nowUtc)
        {
            // Cut to its length only once it is scrubbed: half an address or half a name is nothing the scrubber knows. Twice
            // the length is enough to scrub, and keeps a whole file pasted in from holding it up.
            string said = Trimmed(OneLine(scrubber.Scrub(Trimmed(line, 2 * MaxSaidLength))), MaxSaidLength);
            // A long text takes its room from the log, so the request stays inside what the upload service takes.
            var tail = CapLog(log.Select(scrubber.Scrub).ToList(), MaxLogLines, MaxLogBytes - Encoding.UTF8.GetByteCount(said));
            int bytes = tail.Sum(l => Encoding.UTF8.GetByteCount(l) + 1);

            var text = new StringBuilder();
            text.Append("Scarlett problem report\n");
            text.Append("Problem: ").Append(EnglishName(category)).Append('\n');
            text.Append("In the player's words: ").Append(said.Length > 0 ? said : "(nothing added)").Append('\n');
            text.Append("Scarlett: ").Append(Clean(facts.Version)).Append(" (").Append(Clean(facts.Channel)).Append(" channel)\n");
            text.Append("Device: ").Append(Clean(facts.Device)).Append('\n');
            text.Append("Device profile: ").Append(Clean(facts.Profile)).Append('\n');
            text.Append("Windows: ").Append(Clean(facts.Windows)).Append('\n');
            text.Append("Performance control: ").Append(Clean(facts.Control)).Append('\n');
            text.Append("Power way: ").Append(Clean(facts.Power)).Append('\n');
            text.Append("Language: ").Append(Clean(facts.Language)).Append('\n');
            text.Append("Made: ").Append(nowUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)).Append('\n');
            text.Append('\n');
            text.Append("Recent log, the last ").Append(tail.Count.ToString(CultureInfo.InvariantCulture))
                .Append(tail.Count == 1 ? " line" : " lines").Append(", oldest first:\n");
            foreach (var l in tail) text.Append(l).Append('\n');
            return new ProblemReport(category, Trimmed(said, MaxLineLength), facts, text.ToString(), tail.Count, bytes);
        }

        /// <summary>
        /// The end of <paramref name="lines"/> (oldest first) that fits in <paramref name="maxLines"/> lines and
        /// <paramref name="maxBytes"/> UTF-8 bytes, each line counted with its line break. Whole lines are dropped from the
        /// start; a line longer than <see cref="MaxLogLineLength"/> is cut first.
        /// </summary>
        internal static IReadOnlyList<string> CapLog(IReadOnlyList<string> lines, int maxLines, int maxBytes)
        {
            var kept = new List<string>();
            long bytes = 0;
            for (int i = lines.Count - 1; i >= 0 && kept.Count < maxLines; i--)
            {
                string line = Trimmed(lines[i].TrimEnd('\r', '\n'), MaxLogLineLength);
                int size = Encoding.UTF8.GetByteCount(line) + 1;
                if (bytes + size > maxBytes) break;
                bytes += size;
                kept.Add(line);
            }
            kept.Reverse();
            return kept;
        }

        /// <summary>
        /// The request to the upload service's POST /report: the install's random key (for the send limits only), the short
        /// fields for the post, and <see cref="Text"/>.
        /// </summary>
        internal string ToJson(string install)
        {
            using var stream = new MemoryStream();
            using (var json = new Utf8JsonWriter(stream))
            {
                json.WriteStartObject();
                json.WriteNumber("v", 1);
                json.WriteString("install", install);
                json.WriteString("category", WireId(Category));
                json.WriteString("line", Line);
                json.WriteString("version", Short(Facts.Version, 40));
                json.WriteString("channel", Facts.Channel.Equals("Experimental", StringComparison.OrdinalIgnoreCase) ? "experimental" : "stable");
                json.WriteString("device", Short(Facts.Device, 100));
                json.WriteString("windows", Short(Facts.Windows, 60));
                json.WriteString("report", Text);
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        private static string Short(string value, int max) => Trimmed(Clean(value), max);

        /// <summary>One line, without control characters.</summary>
        private static string Clean(string? value) => OneLine(value ?? "");

        private static string OneLine(string value)
        {
            var b = new StringBuilder(value.Length);
            bool space = false;
            foreach (char ch in value)
            {
                if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { space = b.Length > 0; continue; }
                if (space) { b.Append(' '); space = false; }
                b.Append(ch);
            }
            return b.ToString();
        }

        /// <summary>At most <paramref name="max"/> characters, never cutting a surrogate pair in two.</summary>
        private static string Trimmed(string? value, int max)
        {
            string s = (value ?? "").Trim();
            if (s.Length <= max) return s;
            int cut = char.IsHighSurrogate(s[max - 1]) ? max - 1 : max;
            return s[..cut];
        }
    }
}
