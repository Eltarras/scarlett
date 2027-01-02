using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.AdminSetup
{
    /// <summary>How a run of several administrator changes behind one prompt ended.</summary>
    internal enum ElevatedBatchEnd
    {
        /// <summary>No change came to asking for administrator rights: Windows wasn't asked.</summary>
        NotAsked,
        /// <summary>The prompt was turned down (or closed): nothing ran.</summary>
        Declined,
        /// <summary>Windows or security software didn't let it run: nothing ran.</summary>
        Blocked,
        /// <summary>It ran. How each change went is its own to say.</summary>
        Ran,
    }

    /// <summary>
    /// Several changes that each need administrator rights, behind one admin prompt. Each change keeps the code it has
    /// alone: its checks before, its own script, what it makes of the exit code. Only the prompt is shared: where a change
    /// would start PowerShell as administrator it hands its arguments to <see cref="Current"/> instead and waits. Once every
    /// change has either done that or ended without asking, Windows is asked once, for a script that runs each change's
    /// PowerShell after the other (<see cref="Script"/>), and each gets its own exit code back.
    /// Kept apart from what starts the script so it can be checked without Windows.
    /// </summary>
    internal sealed class ElevatedBatch
    {
        /// <summary>One change of the batch: its name in the script's report, and its place to hand its arguments to.</summary>
        internal sealed class Part
        {
            internal Part(string name) => Name = name;

            internal string Name { get; }
            internal TaskCompletionSource<string> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal TaskCompletionSource<(int? StartError, int? ExitCode)> Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            /// <summary>
            /// In place of starting powershell.exe as administrator with <paramref name="arguments"/>: the Windows error when
            /// the shared script couldn't start (1223: declined), or this change's own exit code; neither when it never ran.
            /// A change asks once: a second run would be a second prompt nobody was told of, so it isn't started.
            /// </summary>
            public Task<(int? StartError, int? ExitCode)> RunAsync(string arguments) =>
                Asked.TrySetResult(arguments) ? Ended.Task : Task.FromResult<(int?, int?)>((-1, null));
        }

        private static readonly AsyncLocal<Part?> s_current = new();

        /// <summary>The batch this code runs in, or null when it asks Windows on its own. Flows with the call, across threads.</summary>
        public static Part? Current => s_current.Value;

        /// <summary>
        /// Runs <paramref name="changes"/>, each started here and now in order, behind one prompt. Returns once all have
        /// ended. A change that throws counts as ended; what it threw is in the log.
        /// </summary>
        /// <param name="changes">The changes by name (small letters only), in the order their scripts run.</param>
        /// <param name="start">Runs the shared script as administrator: the Windows error, or its exit code.</param>
        /// <param name="report">Reads what the script left in <see cref="ReportValue"/>.</param>
        public static async Task<ElevatedBatchEnd> RunAsync(IReadOnlyList<(string Name, Func<Task> Work)> changes,
            Func<string, Task<(int? StartError, int? ExitCode)>> start, Func<string?> report)
        {
            var parts = changes.Select(change => new Part(change.Name)).ToList();
            var works = new List<Task>();
            for (int i = 0; i < changes.Count; i++)
            {
                s_current.Value = parts[i];
                try { works.Add(Guarded(changes[i].Name, changes[i].Work)); }
                finally { s_current.Value = null; }
            }
            await Task.WhenAll(parts.Zip(works, (part, work) => (Task)Task.WhenAny(part.Asked.Task, work)));

            var asking = parts.Where(part => part.Asked.Task.IsCompletedSuccessfully).ToList();
            var end = ElevatedBatchEnd.NotAsked;
            if (asking.Count > 0)
            {
                int? startError = -1, exitCode = null;
                IReadOnlyDictionary<string, int> codes = new Dictionary<string, int>();
                try
                {
                    string run = Guid.NewGuid().ToString("N");
                    DebugLogger.Log($"[Admin] asking for admin once for: {string.Join(", ", asking.Select(part => part.Name))}");
                    (startError, exitCode) = await start(Script(run, asking.Select(part => (part.Name, part.Asked.Task.Result)).ToList()));
                    if (startError == null) codes = Codes(report(), run);
                    DebugLogger.Log($"[Admin] {(startError is { } error ? $"it didn't start ({error})" : $"it ended with {exitCode}: {string.Join(", ", codes.Select(code => $"{code.Key} {code.Value}"))}")}");
                }
                catch (Exception ex) { DebugLogger.Log("[Admin] the shared prompt failed: " + ex.Message); }
                end = startError == FpsSetup.PromptDeclined ? ElevatedBatchEnd.Declined
                    : startError != null || ElevatedCommand.Blocked(startError, exitCode) ? ElevatedBatchEnd.Blocked
                    : ElevatedBatchEnd.Ran;
                foreach (var part in asking)
                    // The shared script didn't run: that is every change's answer. A change it never came to has no exit code.
                    part.Ended.TrySetResult(end == ElevatedBatchEnd.Ran ? (null, codes.TryGetValue(part.Name, out int code) ? code : null) : (startError, exitCode));
            }
            await Task.WhenAll(works);
            return end;
        }

        private static async Task Guarded(string name, Func<Task> work)
        {
            try { await work(); }
            catch (Exception ex) { DebugLogger.Log($"[Admin] {name} crashed: {ex.Message}"); }
        }

        // ── The script ────────────────────────────────────────────────────

        /// <summary>Under HKLM: where the script says how each change went. Only an administrator can write there, and anyone can read it.</summary>
        internal const string ReportKey = @"SOFTWARE\Scarlett", ReportValue = "AdminSetupReport";

        /// <summary>
        /// The script behind the one prompt: each change's own PowerShell, one after the other, each a process of its own, so
        /// a change's <c>exit</c>, error or crash can't end the others or change what they see. It inherits the administrator
        /// rights. After each the report is written again, so what ran is known even when the power goes. Nothing hidden: each
        /// change's arguments stand here as they would on a prompt of its own, with their check of the file they run
        /// (<see cref="ElevatedCommand"/>), and this script is checked the same way.
        /// </summary>
        /// <param name="run">This run's mark, so an earlier run's report is never taken for this one's.</param>
        internal static string Script(string run, IReadOnlyList<(string Name, string Arguments)> parts)
        {
            if (run.Length == 0 || !run.All(char.IsAsciiLetterOrDigit)) throw new ArgumentException("Not a run's mark: " + run, nameof(run));
            var calls = new StringBuilder();
            foreach (var (name, arguments) in parts)
            {
                if (name.Length == 0 || !name.All(char.IsAsciiLetterLower)) throw new ArgumentException("Not a change's name: " + name, nameof(parts));
                calls.Append("Invoke-ScarlettPart '").Append(name).Append("' '").Append(PanelOffSetupScript.Quote(arguments)).Append("'\n");
            }
            return $$"""
                $ErrorActionPreference = 'Stop'
                $partKey = 'HKLM:\{{ReportKey}}'
                $partReport = 'run={{run}}'
                $partShell = Join-Path $PSHOME 'powershell.exe'
                function Save-ScarlettReport {
                    try {
                        if (-not (Test-Path -LiteralPath $partKey)) { New-Item -Path $partKey -Force | Out-Null }
                        Set-ItemProperty -LiteralPath $partKey -Name '{{ReportValue}}' -Value $partReport
                    } catch { }
                }
                function Invoke-ScarlettPart([string]$name, [string]$arguments) {
                    $code = -1
                    try {
                        $process = Start-Process -FilePath $partShell -ArgumentList $arguments -NoNewWindow -PassThru
                        # Asked for while it runs, or Windows PowerShell has no exit code to give afterwards.
                        $null = $process.Handle
                        $process | Wait-Process
                        if ($null -ne $process.ExitCode) { $code = $process.ExitCode }
                    } catch { }
                    $script:partReport += ";$name=$code"
                    Save-ScarlettReport
                }
                Save-ScarlettReport
                {{calls}}exit 0
                """;
        }

        /// <summary>Each change's exit code from the report of <paramref name="run"/>; none when it is missing or an earlier run's.</summary>
        internal static IReadOnlyDictionary<string, int> Codes(string? report, string run)
        {
            var codes = new Dictionary<string, int>(StringComparer.Ordinal);
            string[] entries = report?.Split(';') ?? Array.Empty<string>();
            if (entries.Length == 0 || entries[0] != "run=" + run) return codes;
            foreach (string entry in entries.Skip(1))
                if (entry.Split('=') is [var name, var value] && int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int code)) codes[name] = code;
            return codes;
        }
    }
}
