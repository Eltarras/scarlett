$f = Get-ChildItem 'C:\Program Files\Winhanced' -Recurse -Filter 'Winhanced.GameBarShellGate.dll' | Select-Object -First 1
"file: $($f.FullName) $($f.Length) bytes"
$b = [IO.File]::ReadAllBytes($f.FullName)
$out = New-Object System.Collections.Generic.List[string]
foreach ($enc in 'a','u0','u1') {
  if ($enc -eq 'a') { $s = [Text.Encoding]::ASCII.GetString($b) } else { $off = [int]$enc.Substring(1); $s = [Text.Encoding]::Unicode.GetString($b, $off, $b.Length - $off) }
  foreach ($m in [regex]::Matches($s, '[\x20-\x7E]{6,}')) { $out.Add($m.Value) }
}
$out | Where-Object { $_ -match '(?i)gamebar|widget|overlay|aumid|activate|protocol|launch|uri|ms-|xbox|guide|nexus|toggle|show|uiext|AppExtension|IXbox|CLSID|\{[0-9A-F-]{36}\}' } | Select-Object -Unique | Select-Object -First 120
