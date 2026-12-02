Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallManager, Windows.ApplicationModel.Store.Preview, ContentType=WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -like 'IAsyncOperation*' })[0]
function Await($op, [type]$t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(); $task.Result }
$m = New-Object Windows.ApplicationModel.Store.Preview.InstallControl.AppInstallManager
"current installs:"; $m.AppInstallItems | ForEach-Object { "  " + $_.ProductId + " " + $_.PackageFamilyName + " state=" + $_.GetCurrentStatus().InstallState + " " + [int]$_.GetCurrentStatus().PercentComplete + "%" }
foreach ($id in "9NNM7PKZN3JF","9NR1R1XWLCNB") {
  try { "$id allowed=" + (Await ($m.GetIsAppAllowedToInstallAsync($id)) ([bool])) } catch { "$id allowed failed: " + $_.Exception.InnerException.Message }
}
