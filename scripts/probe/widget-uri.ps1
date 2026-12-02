$files = Get-ChildItem 'C:\Program Files\Winhanced' -Recurse -File -Include 'Winhanced*.dll','WH*.dll','Winhanced*.exe','HardwareControl.dll' -ErrorAction SilentlyContinue
foreach ($f in $files) {
  $b = [IO.File]::ReadAllBytes($f.FullName)
  $out = @()
  foreach ($off in 0,1) {
    $u = [Text.Encoding]::Unicode.GetString($b, $off, $b.Length - $off)
    $out += [regex]::Matches($u, '[\x20-\x7E]*(?i:ms-gamebar|gamebarwidget|launchForeground|ActivateWidget|activateAsync|ToggleGameBar|CommandCenterButton|Command Center button|WidgetAumid|_App_Widget)[\x20-\x7E]*') | ForEach-Object Value
  }
  $a = [Text.Encoding]::ASCII.GetString($b)
  $out += [regex]::Matches($a, '[\x20-\x7E]*(?i:ms-gamebar|gamebarwidget|launchForeground|ActivateWidget|CommandCenterButton|_App_Widget)[\x20-\x7E]*') | ForEach-Object Value
  $out = $out | Where-Object { $_.Length -lt 200 } | Select-Object -Unique | Select-Object -First 30
  if ($out) { "## $($f.FullName)"; $out | ForEach-Object { "   $_" } }
}
