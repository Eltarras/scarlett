using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// Notices that the device couldn't come back from a hibernate Scarlett asked for. A small file says since when the
    /// power plans have held Scarlett's hibernate timeout; it goes when they no longer do. When Scarlett starts and the
    /// file is still there, Scarlett didn't get to close. That alone means little (a crash, the power lost), so Windows'
    /// own record decides: Kernel-Boot 16, "Windows failed to resume from hibernate", logged by the start that followed.
    /// The file then remembers the failure until the player has been told. The other way it can fail: the device never got
    /// to hibernate and stopped, noted here while it ran on (<see cref="NoteOverdue"/>) and judged by
    /// <see cref="StuckHibernate"/>. Nothing here depends on suspended games, and nothing is done to them. Free of Windows,
    /// so it can be tested.
    /// </summary>
    internal sealed class HibernateWatch
    {
        public const string FileName = "hibernate-watch.json";

        private readonly string _path;
        private readonly Func<DateTime> _utcNow;

        public HibernateWatch(string path, Func<DateTime>? utcNow = null)
        {
            _path = path;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>
        /// The plans hold Scarlett's timeout, or did when the last run ended: at start, before <see cref="FoundFailure"/>,
        /// it says that run didn't get to close.
        /// </summary>
        public bool UnderWay => Read() is { Failed: false };

        /// <summary>A failure was found and the player hasn't been told yet.</summary>
        public bool FailureToTell => Read()?.Failed == true;

        /// <summary>With <see cref="FailureToTell"/>: the Hibernate setting it happened with, to turn it on again.</summary>
        public string? FailedMode => Read() is { Failed: true } state ? state.Mode : null;

        /// <summary>With <see cref="FailureToTell"/>: the device got stuck hibernating; otherwise it couldn't come back from it.</summary>
        public bool FailedStuck => Read() is { Failed: true, Stuck: true };

        /// <summary>What the look at the last run found out about an overdue hibernate, for the log; null when there was none.</summary>
        public string? StuckVerdict { get; private set; }

        /// <summary>
        /// The plans hold Scarlett's timeout from now on. Keeps the time of a watch already under way. A failure not told yet
        /// is dropped: it switched Hibernate off, so the player has turned it on again, and the next one must be noticed.
        /// </summary>
        public void Begin()
        {
            if (Read() is not { Failed: false }) Write(new State(_utcNow(), Failed: false));
        }

        /// <summary>The plans hold Windows' own timeouts again. A failure not told yet stays.</summary>
        public void End()
        {
            if (!FailureToTell) Delete();
        }

        /// <summary>
        /// The device runs on although Windows should have hibernated it. Kept for the next start, in case it never gets
        /// further. Only the first note of a stretch is kept: later the battery may be low because of it.
        /// </summary>
        public void NoteOverdue(OverdueNote note)
        {
            if (Read() is { Failed: false, Overdue: null } watch) Write(watch with { Overdue = note });
        }

        /// <summary>It slept, hibernated or was used after all. Returns whether there was a note.</summary>
        public bool ForgetOverdue()
        {
            if (Read() is not { Failed: false, Overdue: not null } watch) return false;
            Write(watch with { Overdue = null });
            return true;
        }

        /// <summary>The player has been told.</summary>
        public void Told() => Delete();

        /// <summary>
        /// At start, before anything is planned: whether the last run ended in a hibernate the device didn't come back
        /// from, or got stuck in (<see cref="FailedStuck"/>). <paramref name="query"/> asks Windows' event log
        /// (<see cref="FailedResumeQueryArguments"/>, <see cref="StuckHibernate.Query"/>) and returns null when it can't be
        /// read; then nothing is claimed. Each failure is found once. <paramref name="mode"/>: the setting it happened with
        /// (<see cref="FailedMode"/>). <paramref name="boot"/>: Windows' number for this run of Windows.
        /// </summary>
        public bool FoundFailure(Func<string, string?> query, string mode, long? boot = null)
        {
            if (Read() is not { Failed: false } watch) return false;
            bool stuck = false;
            if (!FailedResume(query(FailedResumeQueryArguments(watch.Since))))
            {
                if (watch.Overdue is { } note) (stuck, StuckVerdict) = StuckHibernate.Judge(note, boot, query);
                if (!stuck)
                {
                    Delete();
                    return false;
                }
            }
            Write(new State(watch.Since, Failed: true, mode, stuck));
            return true;
        }

        /// <summary>The query for Windows' record of a failed resume since <paramref name="sinceUtc"/>: the newest only.</summary>
        public static string FailedResumeQueryArguments(DateTime sinceUtc) =>
            "qe System /q:\"*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and (EventID=16) and TimeCreated[@SystemTime>='"
            + sinceUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)
            + "']]]\" /f:xml /c:1 /rd:true";

        /// <summary>Whether there is such an event in the query's XML.</summary>
        public static bool FailedResume(string? eventsXml) => eventsXml != null && Regex.IsMatch(eventsXml, @"<EventID[^>]*>\s*16\s*<");

        private sealed record State(DateTime Since, bool Failed, string? Mode = null, bool Stuck = false, OverdueNote? Overdue = null);

        private State? Read()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                var node = JsonNode.Parse(File.ReadAllText(_path));
                if (!DateTime.TryParse((string?)node?["since"], CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var since)) return null;
                var overdue = node?["overdue"] is JsonObject o ? new OverdueNote((long?)o["boot"], (double?)o["percent"]) : null;
                return new State(since, (bool?)node?["failed"] == true, (string?)node?["mode"], (bool?)node?["stuck"] == true, overdue);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Sleep] hibernate: the watch file is unreadable: {ex.Message}");
                return null;
            }
        }

        private void Write(State state)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var node = new JsonObject
                {
                    ["since"] = state.Since.ToString("O", CultureInfo.InvariantCulture), ["failed"] = state.Failed, ["mode"] = state.Mode,
                };
                if (state.Stuck) node["stuck"] = true;
                if (state.Overdue is { } overdue) node["overdue"] = new JsonObject { ["boot"] = overdue.Boot, ["percent"] = overdue.Percent };
                string text = node.ToJsonString();
                string temp = _path + ".tmp";
                // On the drive before the device sleeps: it is read after a start that lost everything else.
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: the watch file couldn't be written: {ex.Message}"); }
        }

        private void Delete()
        {
            try { File.Delete(_path); }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: the watch file couldn't be removed: {ex.Message}"); }
        }
    }
}
