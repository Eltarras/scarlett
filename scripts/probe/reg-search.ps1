$pat = 'ASUSCommandCenter|WinhancedHUD|ScarlettWidget'
foreach ($root in 'HKLM:\SOFTWARE\Microsoft\GameBar','HKCU:\SOFTWARE\Microsoft\GameBar','HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\GameBar','HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR','HKLM:\SOFTWARE\Microsoft\XboxGamingOverlay','HKLM:\SOFTWARE\OEM','HKLM:\SOFTWARE\ASUS','HKLM:\SOFTWARE\WOW6432Node\ASUS','HKLM:\SOFTWARE\Microsoft\Gaming','HKCU:\SOFTWARE\Microsoft\Gaming','HKLM:\SOFTWARE\Policies\Microsoft','HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\OEM','HKLM:\SOFTWARE\Microsoft\GamingServices','HKLM:\SYSTEM\CurrentControlSet\Services\GameInput') {
  if (-not (Test-Path $root)) { continue }
  Get-ChildItem $root -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
    $k = $_
    foreach ($v in $k.Property) {
      $d = [string]$k.GetValue($v)
      if ($d -match $pat -or $v -match $pat -or $k.Name -match $pat) { "{0} | {1} = {2}" -f $k.Name, $v, $d.Substring(0, [Math]::Min(160, $d.Length)) }
    }
  }
}
'--- GameBar key values:'
foreach ($root in 'HKCU:\SOFTWARE\Microsoft\GameBar','HKLM:\SOFTWARE\Microsoft\GameBar') { if (Test-Path $root) { $root; Get-ItemProperty $root | Out-String -Width 200 } }
