$gb = "$env:LOCALAPPDATA\Packages\Microsoft.XboxGamingOverlay_8wekyb3d8bbwe"
'--- profileDataSettings.txt:'
Get-Content "$gb\LocalState\profileDataSettings.txt" -Raw
'--- strings in settings.dat:'
$b = [IO.File]::ReadAllBytes("$gb\Settings\settings.dat")
$u = [Text.Encoding]::Unicode.GetString($b)
[regex]::Matches($u, '[\x20-\x7E]{6,}') | ForEach-Object Value | Where-Object { $_ -match 'idget|ASUS|Winhanced|Command|Favorite|Pinned|Home|Button|Guide|OEM|Device|Ally' } | Select-Object -Unique | Select-Object -First 60
