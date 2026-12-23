<#
.SYNOPSIS
  Opens a finished exe, goes through its tabs and closes it. Fails when a window or a tab does not come up. Changes nothing on the PC.
.EXAMPLE
  .\scripts\try.ps1 .\dist\HusnexaDisk-Portable-1.12.6.exe
#>
param([Parameter(Mandatory)][string]$Exe)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Start-Process $Exe -PassThru
$null = $p.Handle # keeps the exit code readable
try {
    $end = (Get-Date).AddSeconds(90)
    do {
        Start-Sleep -Milliseconds 500
        $p.Refresh()
        if ($p.HasExited) { throw "The app ended by itself with $($p.ExitCode)." }
        if ((Get-Date) -gt $end) { throw 'No window after 90 seconds.' }
    } until ($p.MainWindowHandle -ne 0)
    $window = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $byId = [Windows.Automation.AutomationElement]::AutomationIdProperty
    $ofApp = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)
    foreach ($tab in 'LargeTab', 'SameTab', 'ChangesTab', 'CleanTab', 'PcTab', 'UndoTab', 'MapTab') {
        $button = $window.FindFirst('Descendants', (New-Object Windows.Automation.PropertyCondition($byId, $tab)))
        if (-not $button) { throw "$tab is not there." }
        $choice = $button.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
        $choice.Select()
        Start-Sleep 2
        # A fault shows itself as a message in a window of its own.
        $open = @([Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $ofApp)) + @($window.FindAll('Children', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Window))))
        if ($open.Count -ne 1) { throw "$tab brought up $($open.Count) windows." }
        if (-not $choice.Current.IsSelected) { throw "$tab was not chosen." }
        "$tab opens"
    }
    $null = $p.CloseMainWindow()
    if (-not $p.WaitForExit(20000)) { throw 'The app does not close.' }
    if ($p.ExitCode -ne 0) { throw "The app ended with $($p.ExitCode)." }
    "$(Split-Path -Leaf $Exe) works"
}
finally { if (-not $p.HasExited) { $p.Kill() } }
