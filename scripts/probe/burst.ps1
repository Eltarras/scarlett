# Saves a burst of small screenshots (about 15 a second for 8 seconds) to %TEMP%\scarlett\burst\ with timestamps,
# to see what the screen does frame by frame (e.g. while the in-game menu opens).
Add-Type -AssemblyName System.Drawing
$dir = Join-Path $env:TEMP 'scarlett\burst'
Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $dir | Out-Null
Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class Fg {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
}
"@
$w = [Fg]::GetSystemMetrics(0); $h = [Fg]::GetSystemMetrics(1)
$sw = [Diagnostics.Stopwatch]::StartNew()
$i = 0
$log = @()
while ($sw.ElapsedMilliseconds -lt 8000) {
    $t = $sw.ElapsedMilliseconds
    $full = New-Object Drawing.Bitmap $w, $h
    $g = [Drawing.Graphics]::FromImage($full); $g.CopyFromScreen(0, 0, 0, 0, $full.Size); $g.Dispose()
    $small = New-Object Drawing.Bitmap 480, 270
    $g = [Drawing.Graphics]::FromImage($small); $g.DrawImage($full, 0, 0, 480, 270); $g.Dispose(); $full.Dispose()
    $small.Save((Join-Path $dir ('{0:000}_{1:00000}.jpg' -f $i, $t)), [Drawing.Imaging.ImageFormat]::Jpeg); $small.Dispose()
    $pid2 = 0; [Fg]::GetWindowThreadProcessId([Fg]::GetForegroundWindow(), [ref]$pid2) | Out-Null
    $name = (Get-Process -Id $pid2 -ErrorAction SilentlyContinue).ProcessName
    $log += ('{0:000} {1,5} ms  front={2}' -f $i, $t, $name)
    $i++
}
$log -join "`n"
