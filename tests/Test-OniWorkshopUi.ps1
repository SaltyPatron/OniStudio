#requires -Version 7.4
using namespace System.Windows.Automation
# Only use UI Automation on the editor instance this test launches. Never apply repairs.
param([Parameter(Mandatory)][string]$Editor)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
function Wait-WorkshopControl([scriptblock]$Find, [string]$Label) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        $process.Refresh()
        if ($process.HasExited) { throw "Editor closed while checking $Label." }
        try { $item = & $Find; if ($item) { return $item } }
        catch [ElementNotAvailableException] {}
        Start-Sleep -Milliseconds 125
    } while ($watch.Elapsed.TotalSeconds -lt 40)
    throw "Timeout waiting for $Label."
}
function Get-WorkshopControl($Root, [string]$Id) {
    $Root.FindFirst([TreeScope]::Descendants, [PropertyCondition]::new([AutomationElement]::AutomationIdProperty, $Id))
}
function Invoke-WorkshopButton($Element) {
    if (!$Element.Current.IsEnabled -or $Element.Current.ProcessId -ne $process.Id) { throw 'Unexpected control state.' }
    $Element.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}
$exe = (Resolve-Path -LiteralPath $Editor).Path
$process = Start-Process -FilePath $exe -WindowStyle Hidden -WorkingDirectory (Split-Path $exe) -PassThru
$main = $null
$dialog = $null
try {
    $main = Wait-WorkshopControl {
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { [AutomationElement]::FromHandle($process.MainWindowHandle) }
    } 'main window'
    $null = Wait-WorkshopControl {
        $value = (Get-WorkshopControl $main StatusText).Current.Name
        if ($value -like 'Loaded *' -or $value -like 'Open a .sav*') { $value }
    } 'startup'
    Invoke-WorkshopButton (Get-WorkshopControl $main WorkshopButton)
    $dialog = Wait-WorkshopControl {
        $windows = $main.FindAll([TreeScope]::Descendants, [PropertyCondition]::new([AutomationElement]::ControlTypeProperty, [ControlType]::Window))
        $windows | Where-Object { $_.Current.Name -eq 'Workshop mods' -and $_.Current.ProcessId -eq $process.Id } | Select-Object -First 1
    } 'Workshop dialog'
    $summary = Wait-WorkshopControl {
        $text = (Get-WorkshopControl $dialog Summary).Current.Name
        if ($text -match '^\d+ mods') { $text }
    } 'folder scan'
    $notice = (Get-WorkshopControl $dialog Notice).Current.Name
    $summary
    $notice
    $all = Get-WorkshopControl $dialog SelectAll
    if ((Get-WorkshopControl $dialog Apply).Current.IsEnabled) { throw 'Repairs enabled without selection.' }
    if ($all.Current.IsEnabled) {
        $all.GetCurrentPattern([TogglePattern]::Pattern).Toggle()
        $totals = Wait-WorkshopControl {
            $t = (Get-WorkshopControl $dialog Totals).Current.Name
            if ($t -match '^[1-9]\d* selected') { $t }
        } 'selection counts'
        $totals
        if ((Get-WorkshopControl $dialog Apply).Current.IsEnabled -eq ($notice -like 'ONI is running*')) {
            throw 'Game running guard did not match the scan.'
        }
        $all.GetCurrentPattern([TogglePattern]::Pattern).Toggle()
        $null = Wait-WorkshopControl { (Get-WorkshopControl $dialog Totals).Current.Name -like '0 selected*' } 'clear selection'
    }
    (Get-WorkshopControl $dialog OnlyIssues).GetCurrentPattern([TogglePattern]::Pattern).Toggle()
    Invoke-WorkshopButton (Get-WorkshopControl $dialog Rescan)
    $null = Wait-WorkshopControl { (Get-WorkshopControl $dialog Rescan).Current.IsEnabled } 'scan completion'
    if ((Get-WorkshopControl $dialog Summary).Current.Name -notmatch '^\d+ mods') { throw 'Rescan failed.' }
    Invoke-WorkshopButton (Get-WorkshopControl $dialog Dismiss)
    $dialog = $null
    'Workshop UI check passed.'
} finally {
    if ($dialog) { $dialog.GetCurrentPattern([WindowPattern]::Pattern).Close() }
    if ($main -and !$process.HasExited) {
        $null = Wait-WorkshopControl { $main.Current.IsEnabled } 'return to editor'
    }
    if ($main -and !$process.HasExited) {
        $main.GetCurrentPattern([WindowPattern]::Pattern).Close()
        if (!$process.WaitForExit(12000)) { throw 'Test editor did not close.' }
    }
}
