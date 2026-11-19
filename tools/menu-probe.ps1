param(
    [int]$WindowPid,
    [string]$Invoke = ""
)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$h = (Get-Process -Id $WindowPid).MainWindowHandle
$root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
$menuCondition = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::MenuItem)
$topItems = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menuCondition)
"top-level menu items:"
$tools = $null
foreach ($item in $topItems) {
    "  " + $item.Current.Name
    if ($item.Current.Name -eq "Tools") { $tools = $item }
}
if ($tools -eq $null) { "no Tools menu found"; exit 1 }
$expand = $tools.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
$expand.Expand()
Start-Sleep -Milliseconds 700
$dropItems = $tools.FindAll([System.Windows.Automation.TreeScope]::Descendants, $menuCondition)
"Tools dropdown:"
$target = $null
foreach ($item in $dropItems) {
    "  " + $item.Current.Name
    if ($item.Current.Name -eq $Invoke) { $target = $item }
}
if ($Invoke -ne "") {
    if ($target -eq $null) { "item '$Invoke' not found"; $expand.Collapse(); exit 1 }
    $invokePattern = $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invokePattern.Invoke()
    "invoked '$Invoke'"
} else {
    $expand.Collapse()
}
