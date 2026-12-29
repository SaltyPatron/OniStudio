#requires -Version 7.4
# Read-only parity checks in a paused, visible area. Compare complete stdio replies.
[CmdletBinding()]
param(
    [string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe",
    [Parameter(Mandatory)][int]$X,
    [Parameter(Mandatory)][int]$Y,
    [ValidateRange(1,32)][int]$Width=32,
    [ValidateRange(1,32)][int]$Height=32
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/OniLiveClient.ps1" -LiveProfile play
$bounds = @{x=$X;y=$Y;width=$Width;height=$Height}
$measurements = [Collections.Generic.List[object]]::new()
function Compare-OniReads([string]$Name,[hashtable]$Base,[hashtable]$Extra) {
    $full = Invoke-Serial $Name $Base
    $size = $script:replyBytes
    $selected = Invoke-Serial $Name ($Base+$Extra)
    $measurements.Add([pscustomobject]@{Tool=$Name;FullBytes=$size;FilteredBytes=$script:replyBytes})
    return @{full=$full;selected=$selected}
}
function Assert-OniFields($Actual,$Expected,[string[]]$Names,[string]$Location) {
    foreach ($field in $Names) {
        if ($Actual.$field -cne $Expected.$field -or $null -eq $Actual.PSObject.Properties[$field]) {
            throw "$Location differs for $field."
        }
    }
}
try {
    Initialize-Client
    $state = Invoke-Serial session_status
    if (!$state.canPlay -or !$state.paused -or !$state.compatible -or $state.profile -ne 'play') { throw 'Use a paused playable colony.' }
    $cells = @{}
    foreach ($name in 'region','fluids') {
        $pair = Compare-OniReads $name $bounds @{mode='layout'}
        $map = $pair.selected.layout
        if (!$map.topFirst -or $map.width -ne $Width -or $map.height -ne $Height -or $map.x -ne $X -or $map.y -ne $Y) { throw 'Unexpected map geometry.' }
        $index = @{}
        if ($name -eq 'region') {
            foreach ($c in $pair.full) { $cells["$($c.x),$($c.y)"] = $c }
            if (!$cells.Count) { throw 'Choose an area with visible cells.' }
        } else {
            foreach ($c in $pair.full.cells) { $index["$($c.x),$($c.y)"] = $c }
        }
        for ($j=0;$j -lt $Height;$j++) {
            $row = $map.rows[$Height-1-$j]
            if ($row.Length -ne $Width*$map.symbolWidth) { throw 'Truncated row.' }
            for ($i=0;$i -lt $Width;$i++) {
                $key = "$($X+$i),$($Y+$j)"
                $symbol = $row.Substring($i*$map.symbolWidth,$map.symbolWidth)
                if (!$cells.ContainsKey($key)) {
                    if ($symbol -ne ('?'*$map.symbolWidth)) { throw "Hidden cell revealed at $key." }
                    continue
                }
                $entry = $map.legend.PSObject.Properties[$symbol].Value
                if ($name -eq 'region') {
                    Assert-OniFields $entry $cells[$key] @('element','solid','foundation','digOrdered','buriedItem','building') $key
                } elseif (!$index.ContainsKey($key)) {
                    if ($symbol -ne ('.'*$map.symbolWidth)) { throw "Unexpected fluid at $key." }
                } else {
                    $raw = $index[$key]
                    Assert-OniFields $entry $raw.ambient @('element','phase') $key
                    foreach ($pipe in 'gasPipe','liquidPipe') {
                        if (($null -eq $entry.$pipe) -ne ($null -eq $raw.$pipe) -or
                            $entry.$pipe.network -ne $raw.$pipe.network -or $entry.$pipe.element -cne $raw.$pipe.contents.element) {
                            throw "Mismatched $pipe at $key."
                        }
                    }
                }
            }
        }
    }
    $status = Invoke-Serial colony_status
    $scene = Invoke-Serial observe
    foreach ($member in $status.crew) {
        $observed = $scene.duplicants | Where-Object id -eq $member.id
        Assert-OniFields $member $observed @('x','y') $member.id
    }
    if ($null -eq $status.alerts -or !$status.crew.Count) { throw 'No alerts field or crew.' }
    $person = @{dupe=$status.crew[0].id}
    $pair = Compare-OniReads behavior $person @{section='work'}
    if (!$pair.selected.work.Count -or $pair.selected.machines -or
        ($pair.full.work|ConvertTo-Json -Compress) -cne ($pair.selected.work|ConvertTo-Json -Compress)) { throw 'Work groups changed.' }
    $pair = Compare-OniReads skill_tree $person @{brief=$true}
    if (!$pair.full.skills.Count -or ($pair.full.skills.id -join ',') -cne ($pair.selected.skills.id -join ',') -or
        $pair.selected.skills[0].PSObject.Properties['description']) { throw 'Skill mismatch.' }
    $pair = Compare-OniReads buildings @{} @{researchedOnly=$true}
    if (($pair.selected.id -join ',') -cne (($pair.full|Where-Object researched).id -join ',')) { throw 'Research filter mismatch.' }
    $pair = Compare-OniReads tech_tree @{} @{availableOnly=$true}
    $known = @($pair.full|Where-Object complete).id
    $eligible = @($pair.full|Where-Object {!$_.complete -and !($_.requires|Where-Object {$_ -notin $known})})
    if (($eligible.id -join ',') -cne ($pair.selected.id -join ',')) { throw 'Eligibility mismatch.' }
    $pair = Compare-OniReads worksite $bounds @{compact=$true;excludeStructural=$true;precision=2}
    if ($pair.selected | Where-Object prefab -in 'Ladder','Tile') { throw 'Structural filter mismatch.' }
    foreach ($item in $pair.full | Where-Object prefab -in 'FarmTile','HydroponicFarm','PlanterBox') {
        if (!($pair.selected | Where-Object { $_.x -eq $item.x -and $_.y -eq $item.y -and $_.prefab -ceq $item.prefab })) {
            throw 'Structural filter hid a planting plot.'
        }
    }
    $pair = Compare-OniReads supplies @{} @{itemsOnly=$true}
    foreach ($item in $pair.selected) {
        $original = $pair.full|Where-Object id -ceq $item.id
        Assert-OniFields $item $original @('id','available') $item.id
    }
    if ($pair.selected) {
        $item = @($pair.selected)[0]
        Assert-OniFields (Invoke-Serial supplies @{tag=$item.id}) $item @('id','available') $item.id
    }
    $pair = Compare-OniReads day_reports @{} @{lastDays=1}
    if ($pair.full) {
        $last = $pair.full | Sort-Object day | Select-Object -Last 1
        if ($last.day -ne $pair.selected.day -or $last.day -ne (Invoke-Serial day_reports @{day=$last.day}).day) { throw 'Wrong report day.' }
    }
    if ((Invoke-Serial observe).seconds -ne $scene.seconds) { throw 'Simulation advanced.' }
    $measurements
} finally { Close-Client }
