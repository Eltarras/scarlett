foreach ($n in 'B9ECED6F.ASUSCommandCenter','WinhancedHUD') {
  $p = Get-AppxPackage $n
  "===== $n  ($($p.InstallLocation))"
  $x = Get-Content -Raw (Join-Path $p.InstallLocation 'AppxManifest.xml')
  $i = $x.IndexOf('microsoft.gameBarUIExtension')
  $s = $x.LastIndexOf('<uap3:Extension', $i); if ($s -lt 0) { $s = $x.LastIndexOf('<Extension', $i) }
  $e = $x.IndexOf('</uap3:Extension>', $i); if ($e -lt 0) { $e = $x.IndexOf('</Extension>', $i) }
  $x.Substring($s, $e - $s + 20)
  ($x | Select-String -Pattern 'Capability Name="[^"]+"' -AllMatches).Matches.Value -join ' '
}
