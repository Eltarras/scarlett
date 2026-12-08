using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>schtasks.exe, run without a window. Used to start Scarlett's elevated tasks without an admin prompt.</summary>
    internal static class Schtasks
    {
        /// <summary>Its exit code, or -1 when it couldn't run or took longer than <paramref name="limit"/>.</summary>
        public static int Run(out string output, TimeSpan limit, params string[] args)
        {
            output = "";
            try
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var arg in args) start.ArgumentList.Add(arg);
                using var process = Process.Start(start);
                if (process == null) return -1;
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(limit))
                {
                    try { process.Kill(); } catch { }
                    output = "timed out";
                    return -1;
                }
                output = string.Join(" ", (stderr.Result + " " + stdout.Result).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim())).Trim();
                return process.ExitCode;
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }
    }
}
