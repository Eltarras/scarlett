using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Scarlett.Services
{
    // One file per freeze, independent of the settings write queue. No paths, memory dumps or game saves.
    internal sealed class QuickResumeJournal(string directory)
    {
        internal enum Phase { Preparing = 1, Held, Releasing }
        internal enum Observation { Unknown, Gone, Running, Frozen }
        internal sealed record ProcessId(int Pid, long Start);
        internal sealed record Record(int Version, Guid Id, Phase State, string Key, string Name, DateTime At,
            bool ForSleep, int WindowPid, ProcessId[] Processes, int[]? Threads = null);

        private string FileFor(Guid id) => Path.Combine(directory, id.ToString("N") + ".qr");

        // Publish the intent before the first native call. A failed write must never start a freeze.
        internal bool Begin(SuspendedGame game, int window, IEnumerable<ProcessId> targets)
        {
            game.JournalId = Guid.NewGuid();
            return Publish(game, Phase.Preparing, window, targets.Where(p => p.Start > 0).ToArray());
        }

        internal bool Mark(SuspendedGame game, Phase phase) =>
            Publish(game, phase, game.WindowPid, game.Pids.Select((pid, i) =>
                new ProcessId(pid, game.Starts.ElementAtOrDefault(i))).ToArray());

        private static bool Valid(Record r) =>
            r.Version == 1 && r.Id != Guid.Empty && Enum.IsDefined(r.State) &&
            !string.IsNullOrWhiteSpace(r.Key) && !string.IsNullOrWhiteSpace(r.Name) &&
            r.Processes is { Length: > 0 and <= 4096 } && r.Processes.All(p => p is { Pid: > 0, Start: > 0 }) &&
            (r.Threads == null || (r.Threads.All(id => id > 0) && r.Threads.Distinct().Count() == r.Threads.Length)) &&
            r.Processes.Select(p => p.Pid).Distinct().Count() == r.Processes.Length &&
            (r.WindowPid == 0 || r.Processes.Any(p => p.Pid == r.WindowPid));

        private bool Publish(SuspendedGame game, Phase phase, int window, ProcessId[] processes)
        {
            var record = new Record(1, game.JournalId, phase, game.Key, game.Name, game.At, game.FrozenForSleep, window, processes, game.Threads.Distinct().ToArray());
            if (!Valid(record)) return false;
            string file = FileFor(record.Id), temp = file + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                var data = JsonSerializer.SerializeToUtf8Bytes(record, ResumeJournalJson.Default.Record);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(SHA256.HashData(data));
                    stream.Write(data);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, file, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[QuickResume] journal {phase} failed: {ex.Message}");
                return false;
            }
        }

        internal void Forget(Guid id)
        {
            if (id == Guid.Empty) return;
            try { File.Delete(FileFor(id)); }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] journal cleanup failed: {ex.Message}"); }
        }

        internal List<Record> Read(out bool damaged)
        {
            damaged = false;
            var records = new List<Record>();
            if (!Directory.Exists(directory)) return records;
            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*.qr"))
                {
                    try
                    {
                        if (new FileInfo(file).Length is <= 32 or > 1048576) throw new InvalidDataException();
                        var bytes = File.ReadAllBytes(file);
                        var data = bytes.AsSpan(32);
                        if (!bytes.AsSpan(0, 32).SequenceEqual(SHA256.HashData(data))) throw new InvalidDataException();
                        var r = JsonSerializer.Deserialize(data, ResumeJournalJson.Default.Record);
                        if (r == null || !Valid(r) || !string.Equals(FileFor(r.Id), file, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException();
                        records.Add(r);
                    }
                    catch (Exception ex)
                    {
                        damaged = true;
                        DebugLogger.Log($"[QuickResume] unreadable journal retained: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                damaged = true;
                DebugLogger.Log($"[QuickResume] journal scan failed: {ex.Message}");
            }
            return records;
        }

        // Reconcile metadata only. Never replay suspend/resume, send keys or kill anything during recovery.
        internal enum Result { Unchanged, Restored, Retired, Uncertain }

        // A later failure in a different process must never consume another suspend count here.
        internal static bool RetryProcess(ProcessId id, HashSet<ProcessId> finished,
            Func<ProcessId, Observation> observe, Func<ProcessId, bool> release)
        {
            if (finished.Contains(id)) return true;
            var state = observe(id);
            if (state == Observation.Unknown || (state == Observation.Frozen && !release(id))) return false;
            finished.Add(id);
            return true;
        }

        internal static bool VerifiedForClose(SuspendedGame game, Func<ProcessId, Observation> observe)
        {
            if (game.Pids.Count == 0 || game.Pids.Count != game.Starts.Count ||
                (game.WindowPid != 0 && !game.Pids.Contains(game.WindowPid))) return false;
            bool frozen = false;
            for (int i = 0; i < game.Pids.Count; i++)
            {
                if (game.Pids[i] <= 0 || game.Starts[i] <= 0) return false;
                var state = observe(new ProcessId(game.Pids[i], game.Starts[i]));
                if (state == Observation.Frozen) frozen = true;
                else if (state != Observation.Gone || game.Pids[i] == game.WindowPid) return false;
            }
            return frozen;
        }

        internal static Result Reconcile(Record r, List<SuspendedGame> games, Func<ProcessId, Observation> observe,
            Action<SuspendedGame>? retryRelease = null)
        {
            var existing = games.Find(g => g.JournalId == r.Id);
            if (existing != null && existing.Key != r.Key) return Result.Uncertain;
            var states = r.Processes.Select(p => (Process: p, State: observe(p))).ToArray();
            if (states.Any(x => x.State == Observation.Unknown))
            {
                // An unreadable helper cannot make a known running window safe to resume or force close.
                if (existing != null && states.Any(x => x.State == Observation.Running ||
                    (x.Process.Pid == r.WindowPid && x.State == Observation.Gone)))
                    games.Remove(existing);
                return Result.Uncertain;
            }
            var frozen = states.Where(x => x.State == Observation.Frozen).Select(x => x.Process).ToArray();
            if (frozen.Length == 0)
            {
                if (existing != null) games.Remove(existing);
                return Result.Retired;
            }
            // Preparing predates StopRunningThreads. A failed Held write must not
            // supersede settings for the very same freeze and process identities.
            var threads = r.State == Phase.Preparing && existing != null &&
                existing.Pids.SequenceEqual(frozen.Select(p => p.Pid)) &&
                existing.Starts.SequenceEqual(frozen.Select(p => p.Start))
                ? existing.Threads.ToArray() : r.Threads ?? Array.Empty<int>();
            // A launcher left behind by a live or ended game cannot stand in for the game.
            if (r.WindowPid != 0 && !frozen.Any(p => p.Pid == r.WindowPid))
            {
                if (existing != null) games.Remove(existing);
                // Only an explicit release owns a retry. Never promote helpers to a game card.
                if (r.State == Phase.Releasing && !games.Any(g => g.Key == r.Key ||
                    frozen.Any(p => g.Pids.Contains(p.Pid))))
                    retryRelease?.Invoke(new SuspendedGame
                    {
                        JournalId = r.Id, Key = r.Key, Name = r.Name, At = r.At,
                        Pids = frozen.Select(p => p.Pid).ToList(),
                        Starts = frozen.Select(p => p.Start).ToList(), Threads = threads.ToList()
                    });
                return Result.Uncertain;
            }
            // Settings may still describe a previous launch when the new journal reaches disk first.
            // Retire a conflicting card only if every one of its original processes is demonstrably gone.
            var conflicts = games.Where(g => g != existing &&
                (g.Key == r.Key || frozen.Any(p => g.Pids.Contains(p.Pid)))).ToList();
            foreach (var other in conflicts)
            {
                if (other.Pids.Count == 0 || other.Pids.Count != other.Starts.Count) return Result.Uncertain;
                for (int i = 0; i < other.Pids.Count; i++)
                {
                    if (other.Pids[i] <= 0 || other.Starts[i] <= 0 ||
                        observe(new ProcessId(other.Pids[i], other.Starts[i])) != Observation.Gone)
                        return Result.Uncertain;
                }
            }
            foreach (var other in conflicts) games.Remove(other);
            if (existing != null && existing.WindowPid == r.WindowPid
                && existing.Threads.SequenceEqual(threads)
                && existing.WindowStart == (frozen.FirstOrDefault(p => p.Pid == r.WindowPid)?.Start ?? 0)
                && existing.Pids.SequenceEqual(frozen.Select(p => p.Pid))
                && existing.Starts.SequenceEqual(frozen.Select(p => p.Start))) return Result.Unchanged;

            var window = frozen.FirstOrDefault(p => p.Pid == r.WindowPid);
            var card = new SuspendedGame
            {
                JournalId = r.Id, Key = r.Key, Name = r.Name, At = r.At, FrozenForSleep = r.ForSleep,
                WindowPid = window?.Pid ?? 0, WindowStart = window?.Start ?? 0,
                Threads = threads.ToList(),
                Pids = frozen.Select(p => p.Pid).ToList(), Starts = frozen.Select(p => p.Start).ToList()
            };
            if (existing != null) games.Remove(existing);
            games.Add(card);
            return Result.Restored;
        }
    }

    [JsonSerializable(typeof(QuickResumeJournal.Record))]
    internal partial class ResumeJournalJson : JsonSerializerContext { }
}
