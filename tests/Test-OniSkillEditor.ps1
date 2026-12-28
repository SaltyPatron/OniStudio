#requires -Version 7.2
# Run under pwsh -STA. Exercises WPF controls in memory without saving edits.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Path,
      [string]$Bin = "$PSScriptRoot/../src/OniStudio/bin/Release/net10.0-windows")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
Add-Type -Path "$Bin/OniSave.dll"
Add-Type -Path "$Bin/OniStudio.dll"
$app = [OniStudio.App]::new()
$app.InitializeComponent()
try {
    $session = [OniStudio.StudioSession]::new()
    $save = [OniSave.Save.ColonySave]::Load((Resolve-Path -LiteralPath $Path).Path)
    $view = [OniStudio.Views.DuplicantsWorkspace]::new($session)
    $session.Bind($save, $null, $Path)
    $roster = $view.FindName('RosterList')
    $panel = $view.FindName('SkillsPanel')
    $view.FindName('TabSkills').IsSelected = $true
    $item = $roster.Items | Select-Object -Skip 1 | Where-Object {
        ![OniSave.Studio.SaveContext]::IsBionic($save, $_.Tag)
    } | Select-Object -First 1
    if (!$item) { throw 'Use a colony with an organic duplicant after the first roster position.' }
    $roster.SelectedItem = $item
    $dupe = $item.Tag
    function Get-FarmingPicker {
        if (![object]::ReferenceEquals($dupe, $roster.SelectedItem.Tag)) { throw 'Roster lost the selected duplicant.' }
        foreach ($box in $panel.Children[1].Children) {
            foreach ($row in $box.Child.Children) {
                if ($row.Children[0].ToolTip -ceq 'Farming1') { return ,$row.Children[0] }
            }
        }
        throw 'Farming I picker missing.'
    }
    $picker = Get-FarmingPicker
    $aptitude = $picker.Parent.Parent.Children[0].Children[0]
    $aptitude.Children[1].Text = '3'
    foreach ($state in 'Unlearned','Learned','Granted') {
        (Get-FarmingPicker).SelectedItem = [OniSave.Studio.SkillAcquisition]$state
        if ((Get-FarmingPicker).SelectedItem.ToString() -cne $state -or
            [OniSave.Studio.DuplicantService]::GetMasteredSkills($dupe).Contains('Farming1') -ne ($state -ne 'Unlearned') -or
            [OniSave.Studio.DuplicantService]::GetGrantedSkills($dupe).Contains('Farming1') -ne ($state -eq 'Granted') -or
            [OniSave.Studio.DuplicantService]::GetAptitudes($dupe, $session.Catalog)['Farming'] -ne 3) {
            throw "Incorrect $state state."
        }
    }
    if (!$session.IsDirty) { throw 'Edit did not mark the save dirty.' }
    "WPF skill acquisition, aptitude and roster selection passed."
} finally { $app.Shutdown() }
