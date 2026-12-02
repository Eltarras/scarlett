Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, [Type]$t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(-1) | Out-Null; $task.Result }
[Windows.ApplicationModel.AppExtensions.AppExtensionCatalog, Windows.ApplicationModel, ContentType = WindowsRuntime] | Out-Null
$cat = [Windows.ApplicationModel.AppExtensions.AppExtensionCatalog]::Open('microsoft.gameBarUIExtension')
$list = Await ($cat.FindAllAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.ApplicationModel.AppExtensions.AppExtension]])
foreach ($e in $list) { '{0} | {1} | {2}' -f $e.DisplayName, $e.Id, $e.Package.Id.FamilyName }
