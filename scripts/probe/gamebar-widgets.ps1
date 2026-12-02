foreach ($p in Get-AppxPackage) {
  try { $m = Get-AppxPackageManifest $p -ErrorAction Stop } catch { continue }
  $x = $m.OuterXml
  if ($x -match 'gameBarUIExtension|XboxGameBarWidget|Armoury|Winhanced|ROG') {
    $ext = ([regex]::Matches($x, 'AppExtension Name="([^"]+)"[^>]*Id="([^"]+)"') | ForEach-Object { $_.Groups[1].Value + ':' + $_.Groups[2].Value }) -join ', '
    "{0} | {1} | {2}`n    ext: {3}" -f $p.Name, $p.Version, $p.PackageFamilyName, $ext
  }
}
'--- folders:'
Get-ChildItem 'C:\Program Files','C:\Program Files (x86)',"$env:LOCALAPPDATA\Programs","$env:LOCALAPPDATA" -Directory -ErrorAction SilentlyContinue | Where-Object Name -match 'Winhanced|ASUS|Armoury' | Select-Object -ExpandProperty FullName
'--- processes:'
Get-Process | Where-Object { $_.ProcessName -match 'Winhanced|Armoury|ArmourySocket|AsusWidget|GameBar' } | Select-Object ProcessName, Id, Path | Format-Table -AutoSize | Out-String -Width 220
