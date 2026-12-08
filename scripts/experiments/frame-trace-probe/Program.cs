// Runs the frame counter's real reader (FrameTrace) and the real setup fragment (FpsSetup.TraceFragment) outside
// Scarlett, to check them on a machine without installing a build:
//   script <account identifier> <file>   write the trace part of the elevated setup as a .ps1 (run that as admin)
//   probe                                may this account trace right now?
//   run [seconds]                        read frames and print each presenting process once a second
// Run "probe" and "run" as the player, unelevated.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Scarlett.Services;

namespace Scarlett.Services
{
    internal static class DebugLogger { public static void Log(string line) => Console.WriteLine("  log: " + line); }
}

internal static class Program
{
    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "script":
                File.WriteAllText(args[2], "$ErrorActionPreference = 'Stop'\r\n" + FpsSetup.TraceFragment(args[1]) + "\r\n\"traceOk=$traceOk\"\r\n");
                Console.WriteLine("wrote " + args[2]);
                return 0;
            case "probe":
            {
                using var trace = new FrameTrace();
                var (outcome, error) = trace.Probe();
                Console.WriteLine($"probe: {outcome} ({error})");
                return outcome == FrameTraceOutcome.Running ? 0 : 1;
            }
            case "run":
            {
                int seconds = args.Length > 1 ? int.Parse(args[1]) : 8;
                using var trace = new FrameTrace();
                var (outcome, error) = trace.Start();
                Console.WriteLine($"start: {outcome} ({error})");
                if (outcome != FrameTraceOutcome.Running) return 1;
                for (int i = 1; i <= seconds; i++)
                {
                    Thread.Sleep(1000);
                    long now = Stopwatch.GetTimestamp();
                    var lines = trace.Read(t => t.Processes(now).Select(pid =>
                    {
                        var recent = t.RecentFramesOf(pid, now);
                        return (Pid: pid, Count: recent.Count, Fps: recent.Count > 0 ? 1000 / recent.Average() : 0);
                    }).ToList());
                    Console.WriteLine($"t+{i}s: " + (lines.Count == 0 ? "nothing presenting" : string.Join(", ",
                        lines.OrderByDescending(l => l.Count).Select(l => $"{Name(l.Pid)}[{l.Pid}] {l.Count} frames in 2 s, {l.Fps:0.0} fps"))));
                }
                trace.Stop();
                Console.WriteLine($"stopped; running: {trace.Running}; read {trace.ReadSummary}");
                return 0;
            }
            default:
                Console.WriteLine("usage: script <sid> <file> | probe | run [seconds]");
                return 2;
        }
    }

    private static string Name(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch { return "?"; }
    }
}
