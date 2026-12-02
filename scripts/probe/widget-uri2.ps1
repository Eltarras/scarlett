$needles = 'ms-gamebar','gamebarwidget','launchForeground','ASUSCommandCenter','WinhancedHUD'
$files = Get-ChildItem 'C:\Program Files\Winhanced' -Recurse -File -Include *.dll,*.exe,*.json -ErrorAction SilentlyContinue | Where-Object { $_.Length -lt 80MB }
foreach ($f in $files) {
  $b = [IO.File]::ReadAllBytes($f.FullName)
  foreach ($n in $needles) {
    foreach ($enc in [Text.Encoding]::ASCII, [Text.Encoding]::Unicode) {
      $pat = $enc.GetBytes($n); $i = 0; $count = 0
      while ($count -lt 4) {
        $i = [Array]::IndexOf($b, $pat[0], $i); if ($i -lt 0) { break }
        $ok = $true; for ($k = 1; $k -lt $pat.Length; $k++) { if ($i + $k -ge $b.Length -or $b[$i + $k] -ne $pat[$k]) { $ok = $false; break } }
        if ($ok) {
          $s = [Math]::Max(0, $i - 40); $len = [Math]::Min(240, $b.Length - $s)
          $ctx = $enc.GetString($b, $s - ($s % $(if ($enc -eq [Text.Encoding]::Unicode) {2} else {1})), $len) -replace '[^\x20-\x7E]', '.'
          "{0} [{1}] {2}" -f $f.Name, $n, $ctx; $count++
        }
        $i++
      }
    }
  }
}
