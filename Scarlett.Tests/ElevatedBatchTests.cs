using Scarlett.Services;
using Scarlett.Services.AdminSetup;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Several administrator changes behind one prompt: each asks where it would have asked Windows, Windows is asked once, and
    /// each hears its own ending. No prompt comes up here: what would start the script is the test's.
    /// </summary>
    public sealed class ElevatedBatchTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

        /// <summary>A change that asks for administrator rights and keeps what it heard.</summary>
        private sealed class Change
        {
            public Change(string name, string? arguments) { Name = name; Arguments = arguments; }
            public string Name { get; }
            public string? Arguments { get; }
            public (int? StartError, int? ExitCode)? Heard { get; private set; }

            public async Task Work()
            {
                await Task.Yield();
                if (Arguments == null) return;
                Heard = await Ask(Arguments);
            }

            private static async Task<(int?, int?)> Ask(string arguments)
            {
                // Deeper in the call and on another thread, as in the services.
                return await Task.Run(() => ElevatedBatch.Current!.RunAsync(arguments));
            }
        }

        private sealed class Windows
        {
            public List<string> Scripts { get; } = new();
            public (int? StartError, int? ExitCode) Answer { get; init; } = (null, 0);
            public Dictionary<string, int> Codes { get; init; } = new();
            private string _run = "";

            public Task<(int?, int?)> Start(string script)
            {
                Scripts.Add(script);
                _run = System.Text.RegularExpressions.Regex.Match(script, "run=([0-9a-f]+)").Groups[1].Value;
                return Task.FromResult(Answer);
            }

            public string? Report() => string.Join(";", new[] { "run=" + _run }.Concat(Codes.Select(c => $"{c.Key}={c.Value}")));
        }

        private static Task<ElevatedBatchEnd> Run(Windows windows, params Change[] changes) =>
            ElevatedBatch.RunAsync(changes.Select(c => (c.Name, (Func<Task>)c.Work)).ToList(), windows.Start, windows.Report).WaitAsync(Limit);

        [Fact]
        public async Task WindowsIsAskedOnceAndEachHearsItsOwnExitCode()
        {
            var windows = new Windows { Codes = { ["a"] = 0, ["b"] = 3 } };
            Change a = new("a", "-one"), b = new("b", "-two");
            Assert.Equal(ElevatedBatchEnd.Ran, await Run(windows, a, b));
            string script = Assert.Single(windows.Scripts);
            Assert.True(script.IndexOf("'a' '-one'", StringComparison.Ordinal) is > 0 and var first && first < script.IndexOf("'b' '-two'", StringComparison.Ordinal));
            Assert.Equal((null, 0), a.Heard);
            Assert.Equal((null, 3), b.Heard);
            Assert.Null(ElevatedBatch.Current);
        }

        [Theory]
        [InlineData(1223, ElevatedBatchEnd.Declined)]
        [InlineData(225, ElevatedBatchEnd.Blocked)] // Windows Security took it for a virus
        internal async Task APromptThatGoesNowhereIsEveryChangesAnswer(int error, ElevatedBatchEnd end)
        {
            Change a = new("a", "-one"), b = new("b", "-two");
            Assert.Equal(end, await Run(new Windows { Answer = (error, null) }, a, b));
            Assert.Equal((error, null), a.Heard);
            Assert.Equal((error, null), b.Heard);
        }

        [Fact]
        public async Task AChangeThatDropsOutIsntWaitedForAndIsntInTheScript()
        {
            var windows = new Windows { Codes = { ["b"] = 0 } };
            Change none = new("a", null), b = new("b", "-two");
            Assert.Equal(ElevatedBatchEnd.Ran, await Run(windows, none, b));
            Assert.DoesNotContain("Invoke-ScarlettPart 'a'", windows.Scripts[0]);
            Assert.Equal((null, 0), b.Heard);
        }

        [Fact]
        public async Task WindowsIsntAskedWhenNothingNeedsIt()
        {
            var windows = new Windows();
            Assert.Equal(ElevatedBatchEnd.NotAsked, await Run(windows, new Change("a", null)));
            Assert.Empty(windows.Scripts);
        }

        [Fact]
        public async Task AChangeThatCrashesLeavesTheOthersAlone()
        {
            var windows = new Windows { Codes = { ["b"] = 0 } };
            var b = new Change("b", "-two");
            var end = await ElevatedBatch.RunAsync(new (string, Func<Task>)[] { ("a", () => throw new InvalidOperationException("a")), ("b", b.Work) },
                windows.Start, windows.Report).WaitAsync(Limit);
            Assert.Equal(ElevatedBatchEnd.Ran, end);
            Assert.Equal((null, 0), b.Heard);
        }

        [Fact]
        public async Task ASecondRunByTheSameChangeIsNotStarted()
        {
            var windows = new Windows { Codes = { ["a"] = 0 } };
            (int?, int?) second = default;
            await ElevatedBatch.RunAsync(new (string, Func<Task>)[] { ("a", async () =>
            {
                var part = ElevatedBatch.Current!;
                await part.RunAsync("-one");
                second = await part.RunAsync("-again");
            }) }, windows.Start, windows.Report).WaitAsync(Limit);
            Assert.Equal((-1, null), second);
            Assert.DoesNotContain("-again", Assert.Single(windows.Scripts));
        }

        [Fact]
        public async Task AnEarlierRunsReportIsNobodysAnswer()
        {
            var a = new Change("a", "-one");
            await ElevatedBatch.RunAsync(new (string, Func<Task>)[] { ("a", a.Work) }, _ => Task.FromResult<(int?, int?)>((null, 0)), () => "run=older;a=0").WaitAsync(Limit);
            Assert.Equal((null, null), a.Heard);
            Assert.Empty(ElevatedBatch.Codes(null, "x"));
            Assert.Equal(-1, ElevatedBatch.Codes("run=x;a=-1;broken", "x")["a"]);
        }

        [Fact]
        public void OnlyPlainNamesGoIntoTheScript()
        {
            Assert.Throws<ArgumentException>(() => ElevatedBatch.Script("x'; exit", new[] { ("a", "") }));
            Assert.Throws<ArgumentException>(() => ElevatedBatch.Script("x", new[] { ("a'", "") }));
            foreach (var item in AdminItems.All) Assert.Matches("^[a-z]+$", AdminItems.Name(item));
        }

        /// <summary>
        /// The script itself, run without administrator rights with its report under a key of the test's own: a part that fails
        /// or ends in its own way doesn't stop the next, and each exit code is told.
        /// </summary>
        [FactOnWindows]
        public void PowerShellRunsEachPartOnItsOwn()
        {
            string name = "ScarlettTest-" + Guid.NewGuid().ToString("N"), folder = Directory.CreateTempSubdirectory("scarlett-batch-").FullName;
            try
            {
                string script = ElevatedBatch.Script("a1b2", new[]
                {
                    ("one", "-NoProfile -NonInteractive -Command \"exit 3\""),
                    ("two", "-NoProfile -NonInteractive -Command \"throw 'it''s broken'\""),
                    ("three", "-NoProfile -NonInteractive -Command \"exit 0\""),
                }).Replace(@"HKLM:\" + ElevatedBatch.ReportKey, @"HKCU:\Software\" + name);
                Assert.DoesNotContain("HKLM", script, StringComparison.OrdinalIgnoreCase);
                string file = Path.Combine(folder, "batch.ps1");
                File.WriteAllText(file, script, new System.Text.UTF8Encoding(true));
                Assert.Equal(0, TestPowerShell.Run(file, folder, TestPowerShell.Limit).Code);
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\" + name);
                Assert.Equal("run=a1b2;one=3;two=1;three=0", key?.GetValue(ElevatedBatch.ReportValue));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(@"Software\" + name, throwOnMissingSubKey: false);
            }
        }
    }
}
