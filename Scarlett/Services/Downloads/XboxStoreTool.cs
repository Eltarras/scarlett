using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Downloads
{
    /// <summary>The Store's tool isn't on this PC, or is too old to be read by a program.</summary>
    internal sealed class StoreToolMissingException() : InvalidOperationException(L10n.Get("StoreToolMissing"));

    /// <summary>
    /// Microsoft's command line tool for the Microsoft Store (<c>store.exe</c>, part of the Store app), as the second way to
    /// install Xbox games: Microsoft's program asks Windows' install service then, not Scarlett. It installs and updates,
    /// and can't pause, cancel or show Windows' queue. Suggested by miaz and Rael.
    /// </summary>
    internal static class XboxStoreTool
    {
        /// <summary>The second way is there at all: on the Experimental channel only.</summary>
        internal static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.XboxStoreTool);

        /// <summary>
        /// The player wants the tool for everything (Settings → Library, under Xbox). Scarlett then never touches Windows'
        /// install service itself: not to install, not to look for updates, and not while a game starts.
        /// </summary>
        internal static bool Chosen => Offered && SettingsStore.Data.XboxStoreTool;

        /// <summary>Windows' own link to the Store app's program. The full path, so that no other store.exe is started.</summary>
        private static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "store.exe");

        internal static bool Installed => File.Exists(Exe);

        /// <summary>
        /// Runs the tool without a window and without input, so it can't be answered: a question ends it. Every line goes to
        /// <paramref name="onLine"/>, on another thread. Ending it, or Scarlett, leaves what Windows has begun going.
        /// </summary>
        /// <returns>Its exit code.</returns>
        internal static async Task<int> RunAsync(IEnumerable<string> arguments, Action<string> onLine, CancellationToken ct)
        {
            if (!Installed) throw new StoreToolMissingException();
            var psi = new ProcessStartInfo(Exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in arguments.Concat(new[] { "--format", "jsonl" })) psi.ArgumentList.Add(argument);
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) DebugLogger.Log($"[StoreTool] {e.Data}"); };
            try { p.Start(); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                DebugLogger.Log($"[StoreTool] didn't start: {ex.NativeErrorCode} {ex.Message}");
                throw new StoreToolMissingException();
            }
            ChildProcessJob.Add(p, "the Store tool");
            try { p.StandardInput.Close(); } catch (IOException) { } // it has ended already
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            using (ct.Register(() => { try { p.Kill(entireProcessTree: true); } catch { } }))
                await p.WaitForExitAsync(CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            return p.ExitCode;
        }

        /// <summary>One question to the tool, with its whole answer. Null when it didn't answer within the time.</summary>
        internal static async Task<StoreToolReading?> AskAsync(TimeSpan within, params string[] arguments)
        {
            var reading = new StoreToolReading();
            using var time = new CancellationTokenSource(within);
            try
            {
                int code = await RunAsync(arguments, line => { lock (reading) reading.Read(line); }, time.Token);
                DebugLogger.Log($"[StoreTool] {arguments[0]}: exit {code}, {reading.Results.Count} results {reading.ErrorCode} {reading.ErrorMessage}");
                return reading.Understood ? reading : null;
            }
            catch (OperationCanceledException) { DebugLogger.Log($"[StoreTool] {arguments[0]}: no answer in {within.TotalSeconds:0} s"); }
            catch (StoreToolMissingException) { DebugLogger.Log("[StoreTool] isn't on this PC"); }
            return null;
        }
    }
}
