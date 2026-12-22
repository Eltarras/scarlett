using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Windows PowerShell for the tests that run a script, with a time limit.</summary>
    internal static class TestPowerShell
    {
        internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

        internal static (int Code, string Output) Run(string file, TimeSpan limit, params string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetTempPath(),
            };
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file }.Concat(arguments)) start.ArgumentList.Add(argument);
            // The build runs from PowerShell 7, whose module folders Windows PowerShell can't load from; without them it finds its own.
            start.Environment.Remove("PSModulePath");
            using var process = Process.Start(start)!;
            // Both streams at once: reading one to the end first could leave PowerShell stuck writing the other.
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            bool ended = process.WaitForExit((int)limit.TotalMilliseconds);
            if (!ended)
            {
                process.Kill(); // this one process, nothing it may have started and nothing else by its name
                process.WaitForExit(10_000);
            }
            // Something the script started can hold the streams open after it.
            bool read = Task.WaitAll(new Task[] { output, errors }, 10_000);
            string text = read ? output.Result + errors.Result : "(its output could not be read to the end)";
            Assert.True(ended, $"{Path.GetFileName(file)} was still running after {limit.TotalSeconds:0} seconds, so it was ended. It may be waiting for something that never comes. Its output:\n{text}");
            return (process.ExitCode, text);
        }
    }

    /// <summary>
    /// Reads a script before a test runs it, and refuses it unless everything in it is known to stay in the test's folder. The
    /// tests run on GitHub as administrator, so a line added to a script later (a registry value, a service, a program by its
    /// path) must stop the test, not happen. PowerShell's own parser reads it; the script itself is not started. Anything the
    /// check doesn't know is refused: commands other than the stand-ins, the script's own functions and a short list with their
    /// parameters; commands and methods named by a variable; .NET calls and objects; and paths that don't lead back to the folder.
    /// </summary>
    internal static class HarmlessScript
    {
        /// <summary>What each script may not do here, by script; empty for one that may run. Nothing in them is run.</summary>
        /// <param name="root">The test's folder, which the scripts may change.</param>
        /// <param name="at">The file the scripts would run from, for $PSScriptRoot.</param>
        internal static string[] Refusals(string root, string at, IEnumerable<string> standIns, params string[] scripts)
        {
            string folder = Path.Combine(root, "check-" + Guid.NewGuid().ToString("N")), toRead = Path.Combine(folder, "scripts");
            Directory.CreateDirectory(toRead);
            for (int i = 0; i < scripts.Length; i++) File.WriteAllText(Path.Combine(toRead, $"{i:000}.ps1"), scripts[i], new UTF8Encoding(true));
            string checker = Path.Combine(folder, "check.ps1");
            File.WriteAllText(checker, Checker, new UTF8Encoding(true));
            var (code, output) = TestPowerShell.Run(checker, TestPowerShell.Limit, "-Folder", toRead, "-Root", root, "-At", at, "-StandIns", string.Join(",", standIns.DefaultIfEmpty("none")));
            var lines = output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            // Only a check that came to its end counts.
            Assert.True(code == 0 && lines.Count > 0 && lines[^1] == $"checked {scripts.Length}", $"The scripts could not be checked, so none was run (exit code {code}):\n{output}");
            Directory.Delete(folder, recursive: true);
            return scripts.Select((_, i) => string.Join("\n", lines.Where(l => l.StartsWith($"{i:000}\t", StringComparison.Ordinal)).Select(l => l[4..]))).ToArray();
        }

        private const string Checker = """
            param([string]$Folder, [string]$Root, [string]$At, [string]$StandIns)
            $ErrorActionPreference = 'Stop'
            $stubs = @($StandIns -split ',' | Where-Object { $_ -and $_ -ne 'none' })

            # The commands a script may use as they are. Paths: parameters that must lead into the test's folder, all of them given.
            # Takes: other parameters with a value. Bare: how many values without a parameter's name. Blocks: only { } blocks.
            # Piped: may take its files from the pipeline instead.
            $harmless = @{
                'Join-Path'        = @{ Bare = 2 }
                'Split-Path'       = @{ Bare = 1 }
                'Test-Path'        = @{ Paths = @('LiteralPath') }
                'Get-Item'         = @{ Paths = @('LiteralPath'); Switches = @('Force') }
                'Get-ChildItem'    = @{ Paths = @('LiteralPath'); Takes = @('Filter'); Switches = @('File', 'Directory', 'Force') }
                'Get-Content'      = @{ Paths = @('LiteralPath'); Switches = @('Raw') }
                'Get-FileHash'     = @{ Paths = @('LiteralPath'); Takes = @('Algorithm') }
                'Select-String'    = @{ Paths = @('LiteralPath'); Switches = @('SimpleMatch', 'Quiet'); Bare = 1 }
                'New-Item'         = @{ Paths = @('Path'); Takes = @('ItemType'); Switches = @('Force') }
                'Add-Content'      = @{ Paths = @('LiteralPath'); Takes = @('Value', 'Encoding') }
                'Set-Content'      = @{ Paths = @('LiteralPath'); Takes = @('Value', 'Encoding') }
                'Copy-Item'        = @{ Paths = @('LiteralPath', 'Destination'); Switches = @('Force') }
                'Remove-Item'      = @{ Paths = @('LiteralPath'); Switches = @('Recurse', 'Force'); Piped = $true }
                'Where-Object'     = @{ Blocks = 1 }
                'ForEach-Object'   = @{ Blocks = 1 }
                'Select-Object'    = @{ Takes = @('First') }
                'ConvertFrom-Json' = @{ }
                'ConvertTo-Json'   = @{ }
                'Out-Null'         = @{ }
                'Get-Date'         = @{ }
                'Get-Command'      = @{ Bare = 1 }
            }
            $methods = @('ToString', 'Substring', 'Trim', 'StartsWith', 'AddDays', 'Replace')
            $statics = @('[IO.Path]::GetFileName', '[guid]::NewGuid', '[Runtime.InteropServices.Marshal]::GetLastWin32Error')
            # From a type the script itself compiles: with a stand-in for Add-Type there is no such type to call.
            $compiled = @('[ScarlettNewDev]::UpdateDriverForPlugAndPlayDevices')
            $casts = @('string', 'int', 'ordered', 'pscustomobject', 'void', 'ref')

            $visiting = New-Object 'System.Collections.Generic.List[string]'

            function Kind($a) { if ($null -eq $a) { '' } else { $a.GetType().Name } }

            function Refuse($a, [string]$why) {
                $text = ($a.Extent.Text -split "`r?`n")[0].Trim()
                [Console]::Out.WriteLine("$case`tline $($a.Extent.StartLineNumber): ${why}: $text")
            }

            # A variable's name without its scope.
            function Plain($v) { $v.VariablePath.UserPath -replace '^(script|global|local|private):', '' }

            function LeftNames($a) {
                switch (Kind $a) {
                    'VariableExpressionAst' { Plain $a }
                    'ConvertExpressionAst' { LeftNames $a.Child }
                    'AttributedExpressionAst' { LeftNames $a.Child }
                    'ArrayLiteralAst' { foreach ($e in $a.Elements) { LeftNames $e } }
                }
            }

            # How many folders below the test's folder a path surely is; -1 when that can't be told from the script. $null is 99:
            # a command given no path does nothing.
            function Depth($a) {
                switch (Kind $a) {
                    'CommandExpressionAst' { return (Depth $a.Expression) }
                    'ParenExpressionAst' { return (Depth $a.Pipeline) }
                    'PipelineAst' { return (DepthOfPipe @($a.PipelineElements)) }
                    'ArrayExpressionAst' { return (Lowest @($a.SubExpression.Statements)) }
                    'ArrayLiteralAst' { return (Lowest @($a.Elements)) }
                    'StringConstantExpressionAst' { return (DepthOfText $a.Value) }
                    'VariableExpressionAst' { return (DepthOfVariable $a) }
                    'MemberExpressionAst' {
                        if (-not $a.Static -and $a.Member.Extent.Text -eq 'FullName') { return (Depth $a.Expression) }
                        return -1
                    }
                    'CommandAst' { return (DepthOfCommand $a) }
                }
                return -1
            }

            function Lowest($items) {
                $low = 99
                foreach ($i in $items) { $d = Depth $i; if ($d -lt $low) { $low = $d } }
                return $low
            }

            function DepthOfText([string]$text) {
                if ($text -match '[*?\[]') { return -1 }
                try {
                    if (-not [IO.Path]::IsPathRooted($text)) { return -1 }
                    $full = [IO.Path]::GetFullPath($text)
                } catch { return -1 }
                if ($full -eq $Root) { return 0 }
                if (-not $full.StartsWith($Root + '\', [StringComparison]::OrdinalIgnoreCase)) { return -1 }
                return @($full.Substring($Root.Length + 1).Split('\') | Where-Object { $_ }).Count
            }

            # What goes down a pipeline: its first command's, as long as the others only choose from it.
            function DepthOfPipe($elements) {
                if ($elements.Count -eq 0) { return -1 }
                for ($i = 1; $i -lt $elements.Count; $i++) {
                    if ((Kind $elements[$i]) -ne 'CommandAst' -or @('Where-Object', 'Select-Object') -notcontains $elements[$i].GetCommandName()) { return -1 }
                }
                return (Depth $elements[0])
            }

            function GoesUp($a) {
                $texts = @($a.FindAll({ param($x) $x -is [System.Management.Automation.Language.StringConstantExpressionAst] -or $x -is [System.Management.Automation.Language.ExpandableStringExpressionAst] }, $true))
                return @($texts | Where-Object { $_.Value -match '(^|[\\/])\.\.([\\/]|$)' }).Count -gt 0
            }

            function DepthOfCommand($c) {
                $parts = $c.CommandElements
                switch ($c.GetCommandName()) {
                    'Join-Path' {
                        if ($parts.Count -ne 3 -or (GoesUp $parts[2])) { return -1 }
                        $d = Depth $parts[1]
                        if ($d -lt 0) { return -1 }
                        return $d + 1
                    }
                    'Split-Path' {
                        if ($parts.Count -ne 2) { return -1 }
                        $d = Depth $parts[1]
                        if ($d -lt 1) { return -1 }
                        return $d - 1
                    }
                    { $_ -eq 'Get-Item' -or $_ -eq 'Get-ChildItem' } {
                        for ($i = 1; $i -lt $parts.Count - 1; $i++) {
                            if ((Kind $parts[$i]) -eq 'CommandParameterAst' -and $parts[$i].ParameterName -eq 'LiteralPath' -and -not $parts[$i].Argument) {
                                $d = Depth $parts[$i + 1]
                                if ($d -ge 0 -and $c.GetCommandName() -eq 'Get-ChildItem') { $d++ }
                                return $d
                            }
                        }
                    }
                }
                return -1
            }

            # $_ in a block: what comes down the pipeline to it.
            function DepthOfItem($v) {
                $p = $v.Parent
                while ($p) {
                    if (@('CatchClauseAst', 'TrapStatementAst', 'SwitchStatementAst', 'FunctionDefinitionAst') -contains (Kind $p)) { return -1 }
                    if ((Kind $p) -eq 'ScriptBlockExpressionAst') {
                        $c = $p.Parent
                        if ((Kind $c) -ne 'CommandAst' -or @('Where-Object', 'ForEach-Object') -notcontains $c.GetCommandName() -or (Kind $c.Parent) -ne 'PipelineAst') { return -1 }
                        $index = $c.Parent.PipelineElements.IndexOf($c)
                        if ($index -lt 1) { return -1 }
                        return (DepthOfPipe @($c.Parent.PipelineElements | Select-Object -First $index))
                    }
                    $p = $p.Parent
                }
                return -1
            }

            # Everything the script ever puts in the variable counts, wherever it does.
            function DepthOfVariable($v) {
                $path = $v.VariablePath.UserPath
                if ($path -eq 'null') { return 99 }
                if ($path -eq '_') { return (DepthOfItem $v) }
                if ($path -eq 'PSScriptRoot') { return (DepthOfText ([IO.Path]::GetDirectoryName($At))) }
                $name = Plain $v
                if ($visiting.Contains($name)) { return -1 }
                foreach ($p in $parameters) { if ((Plain $p.Name) -eq $name) { return -1 } }
                foreach ($r in $references) { if (@(LeftNames $r.Child) -contains $name) { return -1 } }
                $visiting.Add($name)
                try {
                    $low = 99
                    $sources = 0
                    foreach ($s in $assignments) {
                        if (@(LeftNames $s.Left) -notcontains $name) { continue }
                        $sources++
                        if ($s.Operator -ne 'Equals' -or (Kind $s.Left) -ne 'VariableExpressionAst') { return -1 }
                        $d = Depth $s.Right
                        if ($d -lt $low) { $low = $d }
                    }
                    foreach ($l in $loops) {
                        if ((Plain $l.Variable) -ne $name) { continue }
                        $sources++
                        $d = Depth $l.Condition
                        if ($d -lt $low) { $low = $d }
                    }
                    if ($sources -eq 0) { return -1 }
                    return $low
                } finally { [void]$visiting.Remove($name) }
            }

            # "& $block": only a function's own [scriptblock] parameter, never set again, and only ever given a block written out.
            function IsOwnBlock($c) {
                $v = $c.CommandElements[0]
                if ($c.InvocationOperator -ne 'Ampersand' -or $c.CommandElements.Count -ne 1 -or (Kind $v) -ne 'VariableExpressionAst') { return $false }
                $f = $c.Parent
                while ($f -and (Kind $f) -ne 'FunctionDefinitionAst') { $f = $f.Parent }
                if (-not $f) { return $false }
                $name = Plain $v
                if (@($f.Parameters | Where-Object { $_ -and (Plain $_.Name) -eq $name -and $_.StaticType -eq [scriptblock] }).Count -ne 1) { return $false }
                foreach ($s in $assignments) { if (@(LeftNames $s.Left) -contains $name) { return $false } }
                foreach ($call in $commands) {
                    if ($call.GetCommandName() -ne $f.Name) { continue }
                    for ($i = 1; $i -lt $call.CommandElements.Count; $i++) {
                        if (@('ConstantExpressionAst', 'ScriptBlockExpressionAst') -notcontains (Kind $call.CommandElements[$i])) { return $false }
                    }
                }
                return $true
            }

            function CheckCommand($c) {
                $name = $c.GetCommandName()
                if (-not $name) {
                    if (-not (IsOwnBlock $c)) { Refuse $c 'a command whose name is only known when it runs' }
                    return
                }
                if ($name -match '[\\/:]') { Refuse $c "$name is started by its path, past any stand-in"; return }
                if ($stubs -contains $name -or $own -contains $name) { return }
                if (-not $harmless.ContainsKey($name)) { Refuse $c "$name has no stand-in and isn't on the list of harmless commands"; return }
                $rule = $harmless[$name]
                $bare = 0
                $paths = 0
                for ($i = 1; $i -lt $c.CommandElements.Count; $i++) {
                    $e = $c.CommandElements[$i]
                    if ((Kind $e) -ne 'CommandParameterAst') {
                        $bare++
                        if ($rule['Blocks'] -and (Kind $e) -ne 'ScriptBlockExpressionAst') { Refuse $c "$name with something other than a { } block" }
                        continue
                    }
                    $p = $e.ParameterName
                    if ($rule['Switches'] -contains $p) { continue }
                    if ($p -ne 'ErrorAction' -and $rule['Takes'] -notcontains $p -and $rule['Paths'] -notcontains $p) { Refuse $c "$name with -$p, which isn't on its list"; return }
                    $value = $e.Argument
                    if ($null -eq $value) {
                        $i++
                        if ($i -ge $c.CommandElements.Count) { Refuse $c "$name with nothing after -$p"; return }
                        $value = $c.CommandElements[$i]
                    }
                    if ($rule['Paths'] -contains $p) {
                        $paths++
                        if ((Depth $value) -lt 1) { Refuse $c "$name on a path that isn't surely in the test's folder ($($value.Extent.Text))" }
                    }
                    if ($p -eq 'ItemType' -and $value.Extent.Text -ne 'Directory') { Refuse $c "$name makes something other than a folder" }
                }
                if ($bare -gt [int]$rule['Bare'] + [int]$rule['Blocks']) { Refuse $c "$name with a value that has no parameter name" }
                if ($rule['Paths'] -and $paths -lt $rule['Paths'].Count) {
                    $before = -1
                    if ($rule['Piped'] -and $c.Parent.PipelineElements.IndexOf($c) -gt 0) {
                        $before = DepthOfPipe @($c.Parent.PipelineElements | Select-Object -First $c.Parent.PipelineElements.IndexOf($c))
                    }
                    if ($before -lt 1) { Refuse $c "$name doesn't say on what, or not surely in the test's folder" }
                }
            }

            function CheckCall($m) {
                if ((Kind $m.Member) -ne 'StringConstantExpressionAst') { Refuse $m 'a method whose name is only known when it runs'; return }
                $method = $m.Member.Value
                if ($m.Static) {
                    $call = "[$($m.Expression.TypeName.FullName)]::$method"
                    if ($statics -contains $call -or ($compiled -contains $call -and $stubs -contains 'Add-Type')) { return }
                    Refuse $m "$call isn't on the list of harmless .NET calls"
                    return
                }
                if ($methods -notcontains $method) { Refuse $m ".$method() isn't on the list of harmless .NET calls"; return }
                if ($method -eq 'Replace') {
                    # A file has a Replace too: only on a variable that is only ever given a text.
                    $texts = @()
                    if ((Kind $m.Expression) -eq 'VariableExpressionAst') {
                        $name = Plain $m.Expression
                        $texts = @($assignments | Where-Object { @(LeftNames $_.Left) -contains $name })
                    }
                    if ($texts.Count -eq 0 -or @($texts | Where-Object { $_.Right.Extent.Text -notmatch "^'[^']*'$" }).Count -gt 0) { Refuse $m '.Replace() on something that may not be a text' }
                }
            }

            $checked = 0
            foreach ($file in @(Get-ChildItem -LiteralPath $Folder -Filter *.ps1 -File | Sort-Object Name)) {
                $case = $file.BaseName
                $tokens = $null
                $faults = $null
                $tree = [System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$faults)
                foreach ($f in @($faults)) { if ($f) { [Console]::Out.WriteLine("$case`tline $($f.Extent.StartLineNumber): it doesn't parse: $(($f.Message -split "`r?`n")[0])") } }
                $all = @($tree.FindAll({ $true }, $true))
                $assignments = @($all | Where-Object { (Kind $_) -eq 'AssignmentStatementAst' })
                $loops = @($all | Where-Object { (Kind $_) -eq 'ForEachStatementAst' })
                $commands = @($all | Where-Object { (Kind $_) -eq 'CommandAst' })
                $parameters = @($all | Where-Object { (Kind $_) -eq 'ParameterAst' })
                $references = @($all | Where-Object { (Kind $_) -eq 'ConvertExpressionAst' -and $_.Type.TypeName.FullName -eq 'ref' })
                $own = @($all | Where-Object { (Kind $_) -eq 'FunctionDefinitionAst' } | ForEach-Object { $_.Name })
                # A stand-in the script defines again would no longer be the test's.
                foreach ($stub in $stubs) { if (@($own | Where-Object { $_ -eq $stub }).Count -ne 1) { Refuse $tree "the stand-in $stub is missing or defined twice" } }
                if (@($assignments | Where-Object { @(LeftNames $_.Left) -contains 'env:ProgramFiles' }).Count -ne 1) { Refuse $tree 'ProgramFiles must be set once, by the test' }
                if ($tree.ScriptRequirements) { Refuse $tree 'a #requires line' }
                foreach ($a in $all) {
                    switch (Kind $a) {
                        'CommandAst' { CheckCommand $a }
                        'InvokeMemberExpressionAst' { CheckCall $a }
                        'BaseCtorInvokeMemberExpressionAst' { Refuse $a 'a class' }
                        'TypeDefinitionAst' { Refuse $a 'a class' }
                        'UsingStatementAst' { Refuse $a 'a using line' }
                        'ConfigurationDefinitionAst' { Refuse $a 'a configuration' }
                        'DynamicKeywordStatementAst' { Refuse $a 'a keyword the check does not know' }
                        'FileRedirectionAst' { if ($a.Location.Extent.Text -ne '$null') { Refuse $a 'output sent to a file' } }
                        'VariableExpressionAst' {
                            if ($a.Splatted) { Refuse $a 'parameters only known when it runs' }
                            if ($a.VariablePath.IsDriveQualified -and $a.VariablePath.UserPath -ne 'env:ProgramFiles') { Refuse $a 'a variable that is a drive''s' }
                        }
                        'AssignmentStatementAst' { if ((Kind $a.Left) -eq 'MemberExpressionAst') { Refuse $a 'a property set on an object' } }
                        'ConvertExpressionAst' { if ($casts -notcontains $a.Type.TypeName.FullName) { Refuse $a "a conversion to [$($a.Type.TypeName.FullName)]" } }
                        'BinaryExpressionAst' { if ($a.Operator -eq 'As') { Refuse $a 'a conversion with -as' } }
                        { $_ -eq 'StringConstantExpressionAst' -or $_ -eq 'ExpandableStringExpressionAst' } {
                            if ($a.Value -match '^\s*([A-Za-z]+:([\\/]|$)|\\\\[^\\\s]|[A-Za-z.]+::)' -and (DepthOfText $a.Value) -lt 0) { Refuse $a "a path outside the test's folder" }
                        }
                    }
                }
                $checked++
            }
            [Console]::Out.WriteLine("checked $checked")
            """;
    }
}
