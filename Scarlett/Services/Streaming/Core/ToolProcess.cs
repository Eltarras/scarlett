using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// The end of a program Scarlett started, until it is really gone. Moonlight 6.2.0 now and then hangs while it exits (in
    /// Qt, about once in a hundred times): it has its exit code, so <see cref="Process.HasExited"/> is true, but it stays, with
    /// its connection to Sunshine open. Sunshine v2026.914.233613 waits for that connection and answers nobody else on its
    /// encrypted port until the process is ended: no pairing works then, and no stream opens.
    /// </summary>
    internal static class ToolProcess
    {
        private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(50);

        /// <summary>Whether Windows has let go of it, not only given it an exit code.</summary>
        public static bool Gone(Process process) => process.WaitForExit(0);

        /// <summary>
        /// Ends it: <paramref name="ask"/> asks its window to close, so that it keeps what it learned, and says whether there was one.
        /// What is still there after that, or after its exit code, is ended. True when it had to be.
        /// </summary>
        public static async Task<bool> EndAsync(Process process, Func<bool> ask, TimeSpan asked, TimeSpan exiting)
        {
            try
            {
                if (!process.HasExited && ask()) await UntilAsync(() => process.HasExited, asked);
                if (process.HasExited) await UntilAsync(() => Gone(process), exiting);
                if (Gone(process)) return false;
                process.Kill();
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return false; } // gone meanwhile
        }

        private static async Task UntilAsync(Func<bool> done, TimeSpan limit)
        {
            for (var watch = Stopwatch.StartNew(); !done() && watch.Elapsed < limit;) await Task.Delay(Look);
        }
    }
}
