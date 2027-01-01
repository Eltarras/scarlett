using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Observation = Scarlett.Services.QuickResumeJournal.Observation;
using Sample = Scarlett.Services.ResumeHealth.Sample;

namespace Scarlett.Services
{
    public static partial class QuickResume
    {
        private static QuickResumeJournal? Journal;
        private static Action<string, NoticeKind>? _notice;

        private static bool BeginJournal(SuspendedGame game, int window, IEnumerable<QuickResumeJournal.ProcessId> targets)
        {
            if (Journal?.Begin(game, window, targets) == true) return true;
            DebugLogger.Log($"[QuickResume] cannot journal {game.Name}, leaving the game running");
            return false;
        }

        private static void RecoverJournal()
        {
            if (DevPreview.FrozenHome) return;
            try
            {
                Journal = new QuickResumeJournal(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "QuickResume"));
                var records = Journal.Read(out bool uncertain);
                bool changed = false, restored = false;
                var retire = new List<Guid>();
                foreach (var record in records.OrderByDescending(r => r.At))
                {
                    QuickResumeJournal.Result result;
                    lock (_gate)
                    {
                        var games = SettingsStore.Data.Suspended;
                        int before = games.Count;
                        result = QuickResumeJournal.Reconcile(record, games, Observe);
                        changed |= before != games.Count;
                    }
                    DebugLogger.Log($"[QuickResume] journal {record.State} {record.Name}: {result}");
                    switch (result)
                    {
                        case QuickResumeJournal.Result.Restored:
                            restored = changed = true;
                            break;
                        case QuickResumeJournal.Result.Retired:
                            changed = true;
                            retire.Add(record.Id);
                            break;
                        case QuickResumeJournal.Result.Uncertain:
                            uncertain = true;
                            break;
                    }
                }
                if (changed) SettingsStore.Save();
                foreach (var id in retire) _ = RetireAsync(id);
                if (uncertain || restored)
                    _ui?.TryEnqueue(() => _notice?.Invoke(L10n.Get(uncertain ? "ResumeJournalUncertain" : "ResumeJournalRecovered"),
                        uncertain ? NoticeKind.Error : NoticeKind.Info));
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] recovery failed: {ex.Message}"); }
        }

        private static Observation Observe(QuickResumeJournal.ProcessId target)
        {
            var start = ReadStart(target.Pid);
            if (start == null) return Observation.Unknown;
            if (!QuickResumeRules.SameProcess(start.Value, target.Start)) return Observation.Gone;
            if (target.Pid == Environment.ProcessId) return Observation.Unknown;
            try
            {
                using var process = Process.GetProcessById(target.Pid);
                using var self = Process.GetCurrentProcess();
                if (process.SessionId != self.SessionId) return Observation.Unknown;
                int suspended = 0, running = 0;
                foreach (ProcessThread thread in process.Threads)
                {
                    using (thread)
                    {
                        if (thread.ThreadState == ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended)
                            suspended++;
                        else running++;
                    }
                }
                if (!SameProcess(target.Pid, target.Start)) return Observation.Unknown;
                if (suspended > 0 && running == 0) return Observation.Frozen;
                if (running > 0 && suspended == 0) return Observation.Running;
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] cannot inspect {target.Pid}: {ex.Message}"); }
            return Observation.Unknown;
        }

        // If a settings write failed, keep the journal so next startup can reject a stale card.
        private static async Task RetireAsync(Guid id)
        {
            if (id == Guid.Empty) return;
            try
            {
                if (await Task.Run(() => SettingsStore.SuspensionRemoved(id))) Journal?.Forget(id);
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] keeping journal: {ex.Message}"); }
        }

        // Only a real wake arms the next resume. The same wake may arrive from multiple Windows notifications.
        private static int _wakeGeneration;
        internal static void NoteWake()
        {
            _wakeGeneration++;
            foreach (var entry in Snapshot()) entry.CheckAfterWake = true;
        }

        internal static string HealthDetail(string key)
        {
            var detail = L10n.Get("QuickResumeGameDetail");
            if (!SettingsStore.Data.QuickResumeHealth.TryGetValue(key, out var health)) return detail;
            string? status = health.Last switch
            {
                Sample.Answered => "ResumeWakeAnswered",
                Sample.Ended => "ResumeWakeEnded",
                Sample.Timeout => health.RecommendExclusion ? "ResumeWakeRepeated" : "ResumeWakeTimeout",
                _ => null
            };
            return status == null ? detail : L10n.Get(status) + " " + detail;
        }

        // Do not block bringing the game back, send input or change focus. Check the original window process twice.
        private static async Task DiagnoseAsync(SuspendedGame entry)
        {
            if (entry.WindowPid == 0 || entry.WindowStart <= 0) return;
            entry.CheckAfterWake = false;
            int generation = _wakeGeneration;
            bool Relevant() => generation == _wakeGeneration && !Sleep.SleepCoordinator.Active && !IsSuspended(entry.Key);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(4));
                if (!Relevant()) return;
                var first = await Task.Run(() => Probe(entry));
                await Task.Delay(TimeSpan.FromSeconds(10));
                if (!Relevant()) return;
                var second = await Task.Run(() => Probe(entry));
                if (Relevant()) RecordHealth(entry, ResumeHealth.Evaluate(first, second));
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] wake check failed: {ex.Message}"); }
        }

        private static Sample Probe(SuspendedGame entry)
        {
            int pid = entry.WindowPid;
            if (!PossiblyHeld(pid, entry.WindowStart)) return Sample.Ended;
            var window = GameSession.MainWindow(new HashSet<int> { pid });
            if (window == IntPtr.Zero || !GameSession.IsForeground(window)) return Sample.Unknown;
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != pid || !SameProcess(pid, entry.WindowStart)) return Sample.Unknown;
            var mark = Stopwatch.GetTimestamp();
            bool answered = SendMessageTimeout(window, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero,
                0x20 /* SMTO_ERRORONEXIT */, 2000, out _) != IntPtr.Zero;
            int error = Marshal.GetLastWin32Error();
            if (!GameSession.IsForeground(window) || !SameProcess(pid, entry.WindowStart)) return Sample.Unknown;
            if (answered) return Sample.Answered;
            // Windows can return zero with no extended error. A quick refusal is not a hang.
            return error == 1460 || (error == 0 && Stopwatch.GetElapsedTime(mark) >= TimeSpan.FromSeconds(2))
                ? Sample.Timeout : Sample.Unknown;
        }

        private static void RecordHealth(SuspendedGame entry, Sample sample)
        {
            var history = SettingsStore.Data.QuickResumeHealth;
            var health = history.GetValueOrDefault(entry.Key) ?? new ResumeHealth();
            DebugLogger.Log($"[QuickResume] {entry.Name} wake check: {sample}");
            if (!health.Record(sample, DateTime.UtcNow)) return;
            history[entry.Key] = health;
            SettingsStore.Save();
            if (sample == Sample.Timeout && health.ConsecutiveTimeouts == 2 && !SettingsStore.Data.QuickResumeExcluded.Contains(entry.Key))
                _notice?.Invoke(entry.Name + " — " + L10n.Get("ResumeWakeRepeated"), NoticeKind.Error);
        }
    }
}
