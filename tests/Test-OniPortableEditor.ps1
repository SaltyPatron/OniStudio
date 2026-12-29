#requires -Version 7.4
# Open an isolated copy through the portable WPF application and verify its published bytes.
using namespace System.Windows.Automation
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Editor,
    [Parameter(Mandatory)][string]$Save,
    [string]$Reader = "$PSScriptRoot/../src/OniStudio/bin/Release/net10.0-windows/OniSave.dll"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PortablePicker {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, string text);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
'@
Add-Type -Path $Reader
$exe = (Resolve-Path -LiteralPath $Editor).Path
$folder = (New-Item -ItemType Directory -Path "$PSScriptRoot/../artifacts/portable-$([guid]::NewGuid().ToString('N'))").FullName
$copy = Join-Path $folder 'Check.sav'
$edited = Join-Path $folder 'Check.edited.sav'
Copy-Item -LiteralPath $Save -Destination $copy
$hash = (Get-FileHash -LiteralPath $copy).Hash
$expected = [OniSave.Save.ColonySave]::Load($copy)
$first = [OniSave.Studio.ScheduleService]::GetSchedules($expected)[0]
if ($null -eq $first.AlarmEnabled) { throw 'The first shift needs an alarm flag.' }
$null = [OniSave.Studio.ScheduleService]::SetScheduleAlarm($first.RawSchedule, !$first.AlarmEnabled)

function Wait-EditorElement([string]$Label, [scriptblock]$Read) {
    $elapsed = [Diagnostics.Stopwatch]::StartNew()
    do {
        $process.Refresh()
        if ($process.HasExited) { throw "Portable editor exited while waiting for $Label." }
        try { $value = & $Read; if ($value) { return $value } }
        catch [ElementNotAvailableException] {}
        Start-Sleep -Milliseconds 150
    } while ($elapsed.Elapsed.TotalSeconds -lt 30)
    throw "Timed out waiting for $Label."
}
function Find-Element($Root, $Property, $Value) {
    $Root.FindFirst([TreeScope]::Descendants,[PropertyCondition]::new($Property,$Value))
}
function Get-EditorControl([string]$Id) {
    Find-Element $main ([AutomationElement]::AutomationIdProperty) $Id
}
function Invoke-EditorControl($Control) {
    if (!$Control.Current.IsEnabled) { throw "Disabled control $($Control.Current.Name)." }
    $Control.GetCurrentPattern([InvokePattern]::Pattern).Invoke()
}

$process = Start-Process -FilePath $exe -WindowStyle Hidden -WorkingDirectory (Split-Path $exe) -PassThru
try {
    $main = Wait-EditorElement 'main window' {
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { [AutomationElement]::FromHandle($process.MainWindowHandle) }
    }
    $null = Wait-EditorElement 'startup' {
        $status = (Get-EditorControl StatusText).Current.Name
        if ($status -like 'Loaded *' -or $status -like 'Open a .sav*') { $status }
    }
    $open = Find-Element $main ([AutomationElement]::NameProperty) 'Open…'
    Invoke-EditorControl $open
    $dialog = Wait-EditorElement 'Open colony' {
        Find-Element $main ([AutomationElement]::NameProperty) 'Open colony'
    }
    # Native file pickers can expose their HWNDs without UIA value or invoke patterns.
    $file = Wait-EditorElement 'filename' {
        $box = Find-Element $dialog ([AutomationElement]::AutomationIdProperty) '1148'
        if ($box) { Find-Element $box ([AutomationElement]::ClassNameProperty) 'Edit' }
    }
    $handle = $dialog.Current.NativeWindowHandle
    if (!$handle -or !$file.Current.NativeWindowHandle -or $file.Current.ProcessId -ne $process.Id -or
        $dialog.Current.ProcessId -ne $process.Id) { throw 'Unexpected Windows file picker.' }
    if ([PortablePicker]::SendMessage($file.Current.NativeWindowHandle,0xC,0,$copy) -eq [IntPtr]::Zero -or
        ![PortablePicker]::PostMessage($handle,0x111,1,0)) { throw 'Unable to open the isolated copy.' }
    $null = Wait-EditorElement 'test copy' { (Get-EditorControl StatusText).Current.Name -ceq 'Loaded Check.sav' }
    $dialog = $null
    (Get-EditorControl NavSchedules).GetCurrentPattern([SelectionItemPattern]::Pattern).Select()
    $alarm = Wait-EditorElement 'alarm checkbox' {
        Find-Element $main ([AutomationElement]::NameProperty) "Alarm for $($first.Name)"
    }
    $alarm.GetCurrentPattern([TogglePattern]::Pattern).Toggle()
    Invoke-EditorControl (Wait-EditorElement 'review button' { Get-EditorControl UnsavedBadge })
    $alarmState = if ($first.AlarmEnabled) { 'enabled' } else { 'muted' }
    $change = "Shift 1 ($($first.Name)) · alarm $alarmState."
    $null = Wait-EditorElement 'specific shift alarm in save comparison' {
        $list = Get-EditorControl DiffList
        if ($list) {
            Find-Element $list ([AutomationElement]::NameProperty) $change
        }
    }
    Invoke-EditorControl (Get-EditorControl SaveButton)
    $null = Wait-EditorElement 'edited copy' { (Get-EditorControl StatusText).Current.Name.StartsWith("Saved $edited.") }
    $actual = [OniSave.Save.ColonySave]::Load($edited)
    $body = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($actual.OriginalBody))
    $wanted = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($expected.WriteBody()))
    if ($body -cne $wanted) { throw 'Saved body differs from the expected one-alarm edit.' }
    if ((Get-FileHash -LiteralPath $copy).Hash -cne $hash) { throw 'Input file changed.' }
    [pscustomobject]@{Edited=$edited; Build=$actual.BuildVersion; Alarm=$first.AlarmEnabled; OriginalUnchanged=$true}
} finally {
    if ($dialog -and !$process.HasExited) {
        try {
            if ($dialog.Current.ProcessId -eq $process.Id) {
                $null = [PortablePicker]::PostMessage($dialog.Current.NativeWindowHandle,0x111,2,0)
                Start-Sleep -Milliseconds 300
            }
        } catch [ElementNotAvailableException] {}
    }
    if (!$process.HasExited) { $null = $process.CloseMainWindow(); $null = $process.WaitForExit(5000) }
    $process.Dispose()
}
