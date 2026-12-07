# Takes away the four trace rules the frame counter's setup writes (run elevated), for a machine where they did not
# exist before, such as the test VM. Lists what it finds first. Do not use it where a rule was there beforehand.
$key = 'HKLM:\SYSTEM\CurrentControlSet\Control\WMI\Security'
foreach ($name in '5c2f6d0e-8a41-4f7b-b9d3-6e1a27c4f0a9', 'ca11c036-0102-4a2d-a6ad-f03cfed5d3c9', '783aca0a-790e-4d7f-8451-aa850511c6b9', '802ec45a-1e99-4b83-9920-87c98277ba9d') {
    $had = $null -ne (Get-Item $key).GetValue($name)
    if ($had) { Remove-ItemProperty -LiteralPath $key -Name $name }
    "{0}: {1}" -f $name, $(if ($had) { 'removed' } else { 'no rule' })
}
"rules in all: " + (Get-Item $key).ValueCount
