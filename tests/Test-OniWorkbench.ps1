#requires -Version 7.2
# Exercise the real editor on a local colony with a Printing Pod and at least one duplicant.
# Mutations are serialized and reopened in memory. No saves are published.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$Bin = "$PSScriptRoot/../src/OniStudio/bin/Release/net10.0-windows",
    [string]$Screenshots
)
$ErrorActionPreference = 'Stop'
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') { throw 'Run with pwsh -STA.' }
$Path = (Resolve-Path -LiteralPath $Path).Path
$original = (Get-FileHash -LiteralPath $Path).Hash
Add-Type -AssemblyName PresentationFramework
Add-Type -Path "$Bin/OniSave.dll"
Add-Type -Path "$Bin/OniStudio.dll"

function Assert-Editor($Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}
function Get-FieldValue($Control, [string]$Name) {
    $Control.GetType().GetField($Name, $binding).GetValue($Control)
}
function Invoke-Click($Button) {
    Assert-Editor $Button.IsEnabled "Disabled or missing button on line $($MyInvocation.ScriptLineNumber) $($Button.Content)"
    $Button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
}
function Flush-View {
    $null = $app.Dispatcher.Invoke([Action]{}, [Windows.Threading.DispatcherPriority]::ApplicationIdle)
}
function Measure-View([string]$Name) {
    $view.Measure([Windows.Size]::new($width, $height))
    $view.Arrange([Windows.Rect]::new(0, 0, $width, $height))
    $view.UpdateLayout()
    Flush-View
    $view.UpdateLayout()
    if (!$Screenshots -or !$Name) { return }
    $null = [IO.Directory]::CreateDirectory($Screenshots)
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new($width, $height, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($view)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $stream = [IO.File]::Create((Join-Path $Screenshots "$Name.png"))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
}
function Open-WorkArea([string]$Name) {
    $window.FindName("Nav$Name").IsChecked = $true
    Measure-View
    Assert-Editor ($window.FindName('WorkspaceHost').Content.ActualWidth -gt 0) "Blank workspace $Name"
}
function Open-Task([string]$Label) {
    $page = $window.FindName('WorkspaceHost').Content.Content
    $action = $page.Children[1].Children | ForEach-Object { $_.Child.Children } |
        Where-Object { $_ -is [Windows.Controls.Button] -and $_.Content -eq $Label } | Select-Object -First 1
    Assert-Editor $action "Missing task $Label"
    Invoke-Click $action
    Measure-View
}
function Get-StackCount($Colony, [string]$Id) {
    @([OniSave.Studio.ColonyItem]::Read($Colony, $session.Catalog) | Where-Object Id -eq $Id).Count
}
function Find-Control($Parent, [type]$Type, [string]$Caption) {
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($Parent); $i++) {
        $node = [Windows.Media.VisualTreeHelper]::GetChild($Parent, $i)
        if ($node -is $Type -and (!$Caption -or $node.Content -like $Caption)) { return $node }
        $found = Find-Control $node $Type $Caption
        if ($found) { return $found }
    }
}

$binding = [Reflection.BindingFlags]'Instance,NonPublic'
$previous = [Threading.SynchronizationContext]::Current
$app = [OniStudio.App]::new()
try {
    # Drain application startup before installing the StartupUri. Only the test window should own navigation.
    Flush-View
    $app.InitializeComponent()
    $window = [OniStudio.MainWindow]::new()
    $view = $window.Content
    $session = Get-FieldValue $window '_session'
    [Threading.SynchronizationContext]::SetSynchronizationContext([Windows.Threading.DispatcherSynchronizationContext]::new($app.Dispatcher))
    $session.Bind($null, $null, $null)
    Assert-Editor (!$window.FindName('SaveButton').IsEnabled) 'Save enabled with no colony.'
    Assert-Editor ((Get-FieldValue $window '_catalogView').FindName('CatalogList').Items.Count -gt 0) 'Installed catalog unavailable without a save.'
    $open = $window.GetType().GetMethod('OpenPath', $binding).Invoke($window, [object[]]@($Path))
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$open.IsCompleted) {
        Flush-View
        if ($timer.Elapsed.TotalSeconds -gt 90) { throw 'Timed out opening save.' }
        Start-Sleep -Milliseconds 15
    }
    $null = $open.GetAwaiter().GetResult()
    Assert-Editor ($session.Save -and $app.Windows.Count -eq 1) $window.FindName('StatusText').Text
    Assert-Editor $window.FindName('NavOverview').IsChecked 'Overview was not the starting workspace.'
    $map = Get-FieldValue $window '_mapView'
    $dupes = Get-FieldValue $window '_duplicantsView'
    $spawner = Get-FieldValue $window '_spawnerView'
    $resources = Get-FieldValue $window '_resourcesView'
    $roster = $dupes.FindName('RosterList')
    $width = 1400
    $height = 820
    [OniStudio.Themes.ThemeManager]::Apply($true)
    Measure-View 'colony'
    Open-Task 'Move the Printing Pod'
    $viewport = $map.FindName('Viewport')
    Assert-Editor ($viewport.Selection.Count -eq 1 -and $viewport.Selection[0].Prefab -eq 'Headquarters') 'Wrong map selection.'
    Measure-View 'pod'
    Invoke-Click $map.FindName('PanelButton')
    Assert-Editor ($map.FindName('Inspector').Visibility -eq 'Collapsed') 'Panel is still open.'
    Invoke-Click $window.FindName('Back')
    Assert-Editor $window.FindName('NavOverview').IsChecked 'Back failed.'
    Invoke-Click $window.FindName('Forward')
    Assert-Editor ($viewport.Selection.Count -eq 1) 'Map selection lost on navigation.'
    Invoke-Click $map.FindName('PanelButton')
    $pod = $viewport.Selection[0].Record
    $x = $pod.X
    $viewport.MovePicked(1, 0)
    Assert-Editor ($pod.X -eq $x + 1) 'Move failed.'
    Invoke-Click $map.FindName('UndoButton')
    Assert-Editor ($pod.X -eq $x) 'Undo failed.'
    Invoke-Click $map.FindName('RedoButton')
    Assert-Editor ($pod.X -eq $x + 1) 'Redo failed.'
    Invoke-Click $map.FindName('UndoButton')
    $box = ($map.MapObjects | Where-Object Prefab -eq 'RationBox' | Select-Object -First 1).Record
    Assert-Editor $box 'Need a Ration Box on the starting asteroid.'
    $bx = $box.X
    $viewport.SetPreview([int]([Math]::Floor($box.X) - [Math]::Floor($pod.X)), [int]([Math]::Floor($box.Y) - [Math]::Floor($pod.Y)))
    Assert-Editor ($map.FindName('PreviewText').Text -like '*building overlap*') 'Missing footprint conflict preview.'
    Assert-Editor ($pod.X -eq $x -and $box.X -eq $bx) 'Preview modified records.'
    $viewport.ToggleObject($box)
    $viewport.MovePicked(1, 0)
    Assert-Editor ($pod.X -eq $x + 1 -and $box.X -eq $bx + 1) 'Group did not move together.'
    Invoke-Click $map.FindName('UndoButton')
    Assert-Editor ($pod.X -eq $x -and $box.X -eq $bx) 'Group undo failed.'
    $map.ShowRooms()
    Measure-View
    (Find-Control $map.FindName('RoomPanel') ([Windows.Controls.CheckBox]) 'Show floor and shaft guides').IsChecked = $true
    Measure-View
    $plan = $viewport.Guides
    $boundary = [OniSave.Studio.RoomPlan]::FirstOpenRow($session.World, $session.Grid, $session.Elements)
    Assert-Editor ($null -ne $boundary -and $plan.Reference -eq $boundary -and $plan.Pitch -eq 5) 'Guide reference or pitch mismatch.'
    Invoke-Click (Find-Control $map.FindName('RoomPanel') ([Windows.Controls.Button]) 'Box above*')
    Assert-Editor ($viewport.Selection.Count -eq 2 -and
        ($viewport.Selection[1].Bounds.Bottom - $viewport.Selection[0].Bounds.Bottom) -eq $plan.Pitch) 'Incorrect placement on adjacent levels.'
    Measure-View 'rooms'
    Invoke-Click $map.FindName('UndoButton')
    Open-WorkArea 'Duplicants'
    $total = $roster.Items.Count
    Assert-Editor ($total -gt 0) 'Need at least one duplicant.'
    $query = $dupes.FindName('RosterSearch')
    $query.Text = [OniSave.Studio.DuplicantService]::GetName($roster.Items[$total - 1].Tag)
    Assert-Editor ($roster.Items.Count -gt 0) 'Roster search lost a saved duplicant.'
    $query.Text = [Guid]::NewGuid().ToString()
    Assert-Editor ($roster.Items.Count -eq 0) 'No-match filter failed.'
    Open-WorkArea 'Overview'
    Open-Task 'Skills & interests'
    Assert-Editor ($roster.Items.Count -eq $total -and $dupes.FindName('TabSkills').IsSelected) 'Filtered roster prevented task navigation.'
    Measure-View 'skills'
    Open-WorkArea 'Overview'
    Open-Task 'Work priorities'
    Measure-View 'priorities'
    $priorityButton = Find-Control $dupes.FindName('PrioritiesPanel') ([Windows.Controls.Button]) 'All work ↑↑'
    $prior = [OniSave.Studio.ScheduleService]::GetChorePriorities($roster.SelectedItem.Tag, $session.Catalog)
    Invoke-Click $priorityButton
    $raised = [OniSave.Studio.ScheduleService]::GetChorePriorities($roster.SelectedItem.Tag, $session.Catalog)
    Assert-Editor ($raised.Count -gt 0) 'No work groups found.'
    for ($i = 0; $i -lt $raised.Count; $i++) {
        $group = $session.Catalog.ChoreDefinitions[$raised[$i].Item1]
        $expected = if ($group.UserPrioritizable) { 5 } else { $prior[$i].Item2 }
        Assert-Editor ($raised[$i].Item2 -eq $expected) "Unexpected change for $($group.Id)"
    }
    $dupes.FindName('TabSuper').IsSelected = $true
    Measure-View
    $super = $dupes.FindName('SuperPanel')
    $dupe = $roster.SelectedItem.Tag
    $identity = [OniSave.Studio.DuplicantService]::GetPersonality($dupe, $session.Catalog)
    $palette = Find-Control $super ([Windows.Controls.ComboBox])
    $clothes = [OniSave.Studio.SuperOutfit]::Cobalt
    $palette.SelectedItem = $palette.Items | Where-Object Tag -eq $clothes | Select-Object -First 1
    Assert-Editor $palette.SelectedItem.IsEnabled 'Installed wardrobe lacks the requested outfit.'
    Invoke-Click (Find-Control $super ([Windows.Controls.Button]) 'Clothes only')
    $wanted = [OniSave.Studio.DuplicantService]::OutfitPieces($session.Catalog, $clothes).Id | Sort-Object
    $worn = [OniSave.Studio.DuplicantService]::GetOutfit($dupe, $session.Catalog, 'Clothing').Id | Sort-Object
    Assert-Editor (($wanted -join ',') -ceq ($worn -join ',') -and $identity -ceq
        [OniSave.Studio.DuplicantService]::GetPersonality($dupe, $session.Catalog)) 'Clothing did not match the installed slots or personality changed.'

    foreach ($group in 'Ingredients','Medical Supplies','Food') {
        Open-WorkArea 'Overview'
        Open-Task $group
        $items = $spawner.FindName('CatalogList').Items
        Assert-Editor ($items.Count -gt 0 -and $spawner.FindName('AllCategories').SelectedItem -eq $group) "Missing category $group"
        foreach ($item in $items) { Assert-Editor ($item.Matches($group)) "Unexpected $($item.Id) in $group" }
    }
    $spawner.Browse('Food','MushBar')
    Measure-View 'food'
    foreach ($name in '_amountField','_qtyField','_unitBox') {
        $field = Get-FieldValue $spawner $name
        Assert-Editor ($field.ActualWidth -gt 0 -and $field.ActualHeight -gt 0) "Missing input $name"
    }
    $catalog = $spawner.FindName('CatalogList')
    Assert-Editor ($catalog.SelectedItem.Id -eq 'MushBar' -and $spawner.FindName('SpawnSummary').Text -match 'kcal') 'Missing nutrition.'
    Assert-Editor ($catalog.Items.Count -eq 1) 'An exact task link did not isolate the prefab.'
    $unit = Get-FieldValue $spawner '_unitBox'
    $amount = Get-FieldValue $spawner '_amountField'
    $amountBox = Get-FieldValue $amount '_box'
    $spec = $session.Catalog.Prefab('MushBar')
    $unit.SelectedItem = $unit.Items | Where-Object Content -eq 'kg'
    $amountBox.Text = (2 * $spec.Units.KgPerUnit).ToString([Globalization.CultureInfo]::InvariantCulture)
    $mass = $spawner.FindName('SpawnSummary').Text
    $unit.SelectedItem = $unit.Items | Where-Object Content -eq 'units'
    $amountBox.Text = '2'
    Assert-Editor ($mass -eq $spawner.FindName('SpawnSummary').Text -and $mass -like '*2 units*') 'Mass and unit previews disagree.'
    $amountBox.Text = '1'
    $target = Get-FieldValue $spawner '_destKindBox'
    $target.SelectedItem = $target.Items | Where-Object Tag -eq 'CustomCoords'
    Measure-View
    $pickButton = Find-Control $spawner.FindName('DestinationHost') ([Windows.Controls.Button]) 'Pick on Map'
    Invoke-Click $pickButton
    Assert-Editor $viewport.PickingCoordinates 'Tile picking did not start.'
    $cx = $viewport.SelectedX + 1
    $cy = $viewport.SelectedY
    $map.GetType().GetMethod('OnCellSelected', $binding).Invoke($map, [object[]]@([int]$cx, [int]$cy))
    $wx = [OniSave.Save.ColonyWorlds]::WorldOriginX($session.World) + $cx
    $wy = [OniSave.Save.ColonyWorlds]::WorldOriginY($session.World) + $cy
    Assert-Editor ($window.FindName('NavSpawner').IsChecked -and !$viewport.PickingCoordinates -and
        $spawner.FindName('SpawnTarget').Text -eq "World tile ($wx, $wy)") 'Tile picking lost its target or workspace.'
    Invoke-Click $pickButton
    Open-WorkArea 'Duplicants'
    Assert-Editor (!$viewport.PickingCoordinates) 'Abandoned tile pick is still active.'
    Open-WorkArea 'Spawner'
    $target.SelectedIndex = 0
    $spawner.FindName('SearchBox').Text = [Guid]::NewGuid().ToString()
    Assert-Editor (!$spawner.FindName('HeaderSpawnBtn').IsEnabled -and !$spawner.FindName('SpawnSummary').Text) 'Stale spawn after no matches.'
    $spawner.Browse('Food','FieldRation')
    Measure-View
    $qty = Get-FieldValue $spawner '_qtyField'
    (Get-FieldValue $qty '_box').Text = '2'
    Assert-Editor ($spawner.FindName('SpawnSummary').Text -match '^2 × ') 'Total did not update.'
    $before = Get-StackCount $session.Save 'FieldRation'
    Invoke-Click $spawner.FindName('HeaderSpawnBtn')
    Invoke-Click $spawner.FindName('StacksButton')
    $stacks = $resources.FindName('ItemStacks')
    Assert-Editor ($stacks.Items.Count -eq $before + 2) "Unexpected stack count $($stacks.Items.Count) after spawning. $($window.FindName('StatusText').Text)"
    foreach ($row in $stacks.Items) { Assert-Editor ($row.Item.Id -ceq 'FieldRation') 'Inexact prefab match.' }
    Invoke-Click $resources.FindName('SpawnMoreButton')
    Assert-Editor ($catalog.SelectedItem.Id -eq 'FieldRation') 'Inventory link failed.'
    Invoke-Click $spawner.FindName('HeaderAddBasketBtn')
    Assert-Editor ($spawner.FindName('BasketButton').Content -eq 'Basket (2)') 'Basket did not count objects.'
    $copy = [OniSave.Save.ColonySave]::Load($session.Save.Write())
    Assert-Editor ((Get-StackCount $copy 'FieldRation') -eq $before + 2) 'Spawned records lost on reopen.'
    Assert-Editor ($session.IsDirty -and $window.FindName('UnsavedBadge').Visibility -eq 'Visible') 'Dirty edit hidden.'
    Invoke-Click $window.FindName('UnsavedBadge')
    $diff = (Get-FieldValue $window '_historyView').FindName('DiffList')
    $timer.Restart()
    while ($diff.Items[0] -like 'Comparing*') {
        Flush-View
        if ($timer.Elapsed.TotalSeconds -gt 60) { throw 'Review timed out.' }
        Start-Sleep -Milliseconds 15
    }
    Assert-Editor ($diff.Items[0] -like 'Save data changed*') "Missing disk comparison $($diff.Items[0])"
    Measure-View 'review'
    Open-WorkArea 'Schedules'
    $shifts = Get-FieldValue $window '_schedulesView'
    $initialShifts = [OniSave.Studio.ScheduleService]::GetSchedules($session.Save)
    if ($shifts.FindName('EnableAlarms').IsEnabled) { Invoke-Click $shifts.FindName('EnableAlarms') }
    Assert-Editor (!($initialShifts | Where-Object { !$_.AlarmEnabled })) 'Enable all missed a shift.'
    $shifts.FindName('ShiftQuery').Text = [Guid]::NewGuid().ToString()
    Invoke-Click $shifts.FindName('MuteAlarms')
    $shifts.FindName('ShiftQuery').Clear()
    Measure-View 'muted-shifts'
    Assert-Editor (!($initialShifts | Where-Object AlarmEnabled)) 'Mute all missed a filtered shift.'
    $timeline = Find-Control $shifts.FindName('RootPanel') ([OniStudio.Controls.ScheduleTimelineControl])
    $alarm = $timeline.AlarmToggle
    Assert-Editor ($alarm.IsEnabled -and !$alarm.IsChecked) 'Alarm checkbox out of sync.'
    $alarm.GetType().GetMethod('OnClick', $binding).Invoke($alarm, $null)
    $roundTrip = [OniSave.Studio.ScheduleService]::GetSchedules([OniSave.Save.ColonySave]::Load($session.Save.Write()))
    Assert-Editor ($roundTrip[0].AlarmEnabled -and @($roundTrip | Where-Object AlarmEnabled).Count -eq 1) 'Wrong alarm selection after reopen.'
    Assert-Editor ($shifts.FindName('AlarmCount').Text -like '* 1 of *') 'Alarm total did not update.'
    Invoke-Click $shifts.FindName('MuteAlarms')
    $shifts.OpenBuilder(24)
    Measure-View
    $pattern = Find-Control $shifts.FindName('RootPanel') ([Windows.Controls.ComboBox])
    $pattern.SelectedItem = $pattern.Items | Where-Object Tag -eq 'SleepThenBreak'
    Measure-View 'shift-builder'
    Invoke-Click (Find-Control $shifts.FindName('RootPanel') ([Windows.Controls.Button]) 'Individual priorities')
    Assert-Editor ($window.FindName('NavDuplicants').IsChecked -and $dupes.FindName('TabPriorities').IsSelected) 'Priority link failed.'
    Open-WorkArea 'Schedules'
    Invoke-Click (Find-Control $shifts.FindName('RootPanel') ([Windows.Controls.Button]) 'Rebuild shifts')
    $rebuilt = [OniSave.Studio.ScheduleService]::GetSchedules([OniSave.Save.ColonySave]::Load($session.Save.Write()))
    Assert-Editor ($rebuilt.Count -eq 24 + @($initialShifts | Where-Object IsBionic).Count -and
        !($rebuilt | Where-Object AlarmEnabled)) 'Wrong shift count or unexpected alarm on rebuild.'
    for ($i = 0; $i -lt 24; $i++) {
        $blocks = $rebuilt[$i].Blocks
        Assert-Editor ($blocks[($i + 23) % 24] -eq 'Sleep' -and $blocks[$i] -eq 'Sleep' -and
            $blocks[($i + 1) % 24] -eq 'Recreation' -and $blocks[($i + 2) % 24] -eq 'Recreation') "Wrong rest order on shift $i."
    }
    $window.GetType().GetMethod('FindClick', $binding).Invoke($window, [object[]]@($window, [Windows.RoutedEventArgs]::new()))
    $window.FindName('FindText').Text = 'Spawn MushBar'
    Assert-Editor ($window.FindName('FindResults').SelectedItem.Prefab -ceq 'MushBar') 'Exact ID did not precede partial matches.'
    $window.FindName('FindText').Text = 'Spawn =MushBar'
    Measure-View 'find'
    Assert-Editor ($window.FindName('FindResults').Items.Count -eq 1) 'Missing or ambiguous finder result.'
    $window.GetType().GetMethod('RunResult', $binding).Invoke($window, $null)
    Assert-Editor ($catalog.SelectedItem.Id -ceq 'MushBar') 'Finder went to the wrong item.'

    foreach ($width in 1010, 1400) {
        $height = if ($width -eq 1010) { 650 } else { 820 }
        [OniStudio.Themes.ThemeManager]::Apply($width -eq 1400)
        $window.Width = $width
        $window.GetType().GetMethod('ApplyRailWidth', $binding).Invoke($window, $null)
        foreach ($name in 'Overview','Map','Duplicants','Schedules','Spawner','Resources','World','Geysers','History','Catalog','Raw') {
            Open-WorkArea $name
            Measure-View "$width-$name"
        }
    }
    Assert-Editor ((Get-FileHash -LiteralPath $Path).Hash -eq $original) 'The source file changed.'
    [pscustomobject]@{ Build=$copy.BuildVersion; Crew=$total; Worlds=$window.FindName('WorldPicker').Items.Count; StacksBefore=$before; StacksAfter=$stacks.Items.Count; OriginalUnchanged=$true }
}
finally {
    [Threading.SynchronizationContext]::SetSynchronizationContext($previous)
    $app.Shutdown()
}
