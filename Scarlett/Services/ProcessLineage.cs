using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// Who started whom, as Windows reports it when a process is created: a bounded record of process ids and their
    /// parents, fed by WMI's process-start events. A snapshot only sees a parent while it is still alive — a launcher
    /// that hands over and exits between two polls leaves nothing to follow — but the event of what it started names
    /// that parent all the same. Nothing is recorded when WMI won't report; the family is then followed by the
    /// snapshot alone, as it always was.
    /// </summary>
    public static class ProcessLineage
    {
        private const int Capacity = 8192;
        private static readonly ConcurrentDictionary<uint, (uint Parent, string Name, DateTime At)> Edges = new();
        private static ManagementEventWatcher? _watcher; // kept for the app's lifetime: a stopped watcher records nothing
        private static int _recording;
        private static bool _refusalNoted;

        /// <summary>Record process starts from now on (once per app; the record runs for the app's lifetime).</summary>
        public static void EnsureRecording()
        {
            if (Interlocked.Exchange(ref _recording, 1) != 0) return;
            try
            {
                var watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace"));
                watcher.EventArrived += OnEvent;
                watcher.Start();
                _watcher = watcher;
            }
            catch (Exception ex)
            {
                // The subscription needs an elevation this app doesn't have, and Windows won't hand it over later in
                // the app's lifetime: not tried again on every launch. The record stays empty; the family is followed
                // by the snapshot alone, as it always was.
                if (!_refusalNoted)
                {
                    _refusalNoted = true;
                    DebugLogger.Log($"[Launch] process starts aren't recorded here ({ex.Message}); following launches by the process list alone");
                }
            }
        }

        private static void OnEvent(object? sender, EventArrivedEventArgs e)
        {
            try
            {
                uint pid = Convert.ToUInt32(e.NewEvent["ProcessID"]);
                uint parent = Convert.ToUInt32(e.NewEvent["ParentProcessID"]);
                string name = e.NewEvent["ProcessName"] as string ?? "";
                if (pid == 0) return;
                Edges[pid] = (parent, name, DateTime.UtcNow);
                if (Edges.Count > Capacity) Prune();
            }
            catch { /* a malformed event is not worth a word */ }
        }

        /// <summary>Drop the oldest third when the record is full: a launch lasts minutes, and only recent spawns matter.</summary>
        private static void Prune()
        {
            int drop = Edges.Count - Capacity / 3 * 2;
            foreach (var oldest in Edges.OrderBy(kv => kv.Value.At).Take(drop).Select(kv => kv.Key).ToList())
                Edges.TryRemove(oldest, out _);
        }

        /// <summary>The process that started <paramref name="pid"/>, as recorded when it was created, or null.</summary>
        public static uint? ParentOf(uint pid) => Edges.TryGetValue(pid, out var edge) ? edge.Parent : null;

        /// <summary>The recorded name of <paramref name="pid"/> (without ".exe"), or null when it isn't in the record.</summary>
        public static string? NameOf(uint pid) => Edges.TryGetValue(pid, out var edge) ? edge.Name : null;
    }
}
