# Summarises a PresentMon CSV per process and swap chain: presents, and frames per second from the average frame
# time. Scarlett's reader reports a process by its busiest swap chain, so that is the row to compare with.
param([string]$Csv = 'C:\probe\pm-compare.csv')
$rows = Import-Csv $Csv
$time = ($rows[0].PSObject.Properties.Name | Where-Object { $_ -in 'MsBetweenPresents', 'FrameTime' } | Select-Object -First 1)
$rows | Group-Object Application, SwapChainAddress | Sort-Object Count -Descending | Select-Object -First 6 | ForEach-Object {
    $ms = ($_.Group | ForEach-Object { [double]$_.$time } | Where-Object { $_ -gt 0 -and $_ -lt 1000 } | Measure-Object -Average).Average
    "{0,-22} chain {1,-20} {2,4} presents, {3:0.0} fps ({4})" -f $_.Group[0].Application, $_.Group[0].SwapChainAddress, $_.Count, $(if ($ms) { 1000 / $ms } else { 0 }), $_.Group[0].Runtime
}
