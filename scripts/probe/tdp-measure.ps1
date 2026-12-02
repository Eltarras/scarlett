$set = (Get-Content C:\dev\scarlett-launcher\scripts\probe\asus-tdp.ps1 -Raw) -replace '(?s)function Show.*',''
$set = $set -replace '(?s)^param\(\[int\]\$Watts\)',''
Invoke-Expression $set
Add-Type @'
using System; using System.Threading; using System.Threading.Tasks;
public static class Burn {
  public static Task Start(int seconds) {
    var end = DateTime.UtcNow.AddSeconds(seconds); var ts = new Task[Environment.ProcessorCount];
    for (int i = 0; i < ts.Length; i++) ts[i] = Task.Factory.StartNew(() => { double x = 1.0001; while (DateTime.UtcNow < end) for (int k = 0; k < 2000000; k++) x = Math.Sqrt(x * 1.0000001 + k); }, TaskCreationOptions.LongRunning);
    return Task.WhenAll(ts);
  }
}
'@
function Load($watts) {
  [void][AtkT]::Set(0x1200A3,$watts); [void][AtkT]::Set(0x1200A0,$watts); [void][AtkT]::Set(0x1200C1,$watts)
  $t = [Burn]::Start(24)
  Start-Sleep 10
  $perf = (Get-Counter '\Processor Information(_Total)\% Processor Performance' -SampleInterval 2 -MaxSamples 4).CounterSamples | Measure-Object CookedValue -Average
  $cpu = (Get-Counter '\Processor(_Total)\% Processor Time').CounterSamples[0].CookedValue
  $em = try { ((Get-Counter '\Energy Meter(*)\Power' -ErrorAction Stop).CounterSamples | ForEach-Object { "{0}={1:N1}W" -f $_.InstanceName, ($_.CookedValue/1000) }) -join " " } catch { "n/a" }
  $t.Wait()
  "{0,2} W limit -> CPU busy {1:N0}%, clock {2:N0}% of base, energy meter: {3}" -f $watts, $cpu, $perf.Average, $em
  Start-Sleep 5
}
Load 8; Load 25
[void][AtkT]::Set(0x1200A3,17); [void][AtkT]::Set(0x1200A0,17); [void][AtkT]::Set(0x1200C1,17); "restored 17 W"
