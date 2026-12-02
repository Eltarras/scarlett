$roots = 'C:\Program Files\Winhanced', "$env:LOCALAPPDATA\Winhanced"
foreach ($r in $roots) {
  Get-ChildItem $r -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.Length -lt 60MB -and $_.Extension -match '\.(dll|exe|json|config|xml|ini|txt)$' } | ForEach-Object {
    $f = $_.FullName
    try { $b = [IO.File]::ReadAllBytes($f) } catch { return }
    $a = [Text.Encoding]::ASCII.GetString($b); $u = [Text.Encoding]::Unicode.GetString($b)
    $hits = foreach ($t in $a, $u) { [regex]::Matches($t, '(ms-gamebar[\w:/\-\._%]{0,120}|ASUSCommandCenter[\w\-\._]{0,60}|qmba6cd70vzyy[\w\-\._]{0,40}|CommandCenter[\w]{0,40}|ArmouryCrate[\w\.]{0,40}|GameBarWidget[\w]{0,40}|0xA6|\b166\b)') | ForEach-Object Value }
    $hits = $hits | Select-Object -Unique | Select-Object -First 25
    if ($hits) { "## $f"; $hits | ForEach-Object { "   $_" } }
  }
}
'--- Game Bar widget state:'
$gb = "$env:LOCALAPPDATA\Packages\Microsoft.XboxGamingOverlay_8wekyb3d8bbwe"
Get-ChildItem "$gb\LocalState","$gb\Settings" -ErrorAction SilentlyContinue | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize | Out-String -Width 200
