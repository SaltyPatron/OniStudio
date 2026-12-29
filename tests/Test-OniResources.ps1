#requires -Version 7.2
# A paused colony with a visible feeding creature, a harvestable plant and a wired battery.
[CmdletBinding()]
param([Parameter(Mandatory)][int]$WireX, [Parameter(Mandatory)][int]$WireY,
      [int]$FeedingCritter, [int[]]$DiningDupe, [int]$AfterEvent = 0,
      [int]$StorageX = -1, [int]$StorageY = -1,
      # Optional visible test locations. Each array is an x,y pair.
      [int[]]$SweepTarget, [int[]]$ClearCenter, [int[]]$BlockedCenter, [int[]]$DistantCenter,
      [string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/OniLiveClient.ps1"
function Assert-ResourceError([string]$Tool, [hashtable]$Query, [string]$Pattern) {
    try { $null = Invoke-Serial $Tool $Query }
    catch { if ($_.Exception.Message -notlike $Pattern) { throw }; return }
    throw "Expected rejection from $Tool."
}
try {
    Initialize-Client
    $scene = Invoke-Serial observe
    if (!$scene.paused) { throw 'Pause ONI before comparing readings.' }
    $list = Invoke-Serial critters
    $animals = @($list.critters | Where-Object { $null -ne $_.kcal })
    if (!$animals.Count) { throw 'No visible creature with a calorie monitor.' }
    foreach ($animal in $animals) {
        $q = Invoke-Serial critter_diet @{critter=$animal.id}
        if ($q.seconds -ne $scene.seconds -or $q.critter.kcal -ne $animal.kcal -or
            $q.critter.id -ne $animal.id -or !$q.diet.Count) { throw "Diet mismatch for $($animal.id)." }
        if ($q.eggs.Count -and [Math]::Abs(($q.eggs.weight | Measure-Object -Sum).Sum - 1) -gt 0.0001) {
            throw "Egg weights do not sum to one for $($animal.id)."
        }
    }
    $observers = @()
    if ($FeedingCritter) {
        $observers += @{kind='critter_meal';key='critter';id=$FeedingCritter;tool='critter_diet'}
    }
    foreach ($diner in $DiningDupe) {
        $observers += @{kind='dupe_meal';key='dupe';id=$diner;tool='meal_target'}
    }
    foreach ($observer in $observers) {
        $key = $observer.key
        $seen = (Invoke-Serial $observer.tool @{$key=$observer.id}).observed
        if (!$seen.enabled -or $seen.error -or !$seen.foods.Count) { throw 'Need an active observer with a recorded meal.' }
        $meals = @()
        $cursor = $AfterEvent
        do {
            $page = Invoke-Serial events @{after=$cursor}
            if ($page.missed -or ($page.next -le $cursor -and $page.latest -gt $cursor)) { throw 'Incomplete event history.' }
            $meals += @($page.events | Where-Object {
                $_.kind -eq $observer.kind -and $_.data.$key -eq $observer.id -and $_.seconds -ge $seen.since
            })
            $cursor = $page.next
        } while ($cursor -lt $page.latest)
        if ($key -eq 'dupe' -and @($meals | Where-Object { !$_.data.chunkId -or !$_.data.sourceId }).Count) {
            throw 'Need both an observed eating source and a portion ID. Start tracking before the meal.'
        }
        if ($meals.Count -ne ($seen.foods.events | Measure-Object -Sum).Sum) { throw 'Meal count mismatch.' }
        foreach ($total in $seen.foods) {
            $entries = @($meals | Where-Object { $_.data.food -ceq $total.food })
            $kcal = ($entries.data.kcal | Measure-Object -Sum).Sum
            if ($entries.Count -ne $total.events -or $kcal -le 0 -or [Math]::Abs($kcal - $total.kcal) -gt 0.0001) {
                throw "Event totals disagree for $($total.food)."
            }
        }
        $seen.foods
    }
    $crop = Invoke-Serial crops | Where-Object InPlanterBox | Select-Object -First 1
    if (!$crop) { throw 'Need a cultivated plant.' }
    $plant = Invoke-Serial plant_status @{plant=$crop.id}
    if ($plant.id -ne $crop.id -or $plant.prefab -cne $crop.prefab -or $plant.growing -ne $crop.growing -or
        $plant.ready -ne $crop.ready -or $plant.seconds -ne $scene.seconds) { throw 'Plant disagrees with crops.' }
    $area = @{x=$plant.x;y=$plant.y;width=1;height=1}
    $cell = Invoke-Serial region $area
    if ($cell.buriedItem -isnot [bool]) { throw 'Missing Buried Item hover marker.' }
    $fluids = Invoke-Serial fluids $area
    $air = $fluids.cells[0].ambient
    if (!$air -or $cell.element -cne $air.element -or $cell.kg -ne $air.kg -or $cell.kelvin -ne $air.kelvin -or
        $cell.germs -ne $air.germs -or $cell.light -ne $plant.lux -or $cell.kg -ne $plant.kg -or
        $fluids.seconds -ne $scene.seconds) { throw 'Plant environment disagrees with region or fluids.' }
    $circuit = Invoke-Serial circuit_at @{x=$WireX;y=$WireY}
    if (!$circuit.batteries.Count -or $circuit.seconds -ne $scene.seconds) { throw 'Need a wired battery.' }
    $stored = ($circuit.batteries.joules | Measure-Object -Sum).Sum
    $capacity = ($circuit.batteries.capacityJ | Measure-Object -Sum).Sum
    $powered = @($circuit.batteries | Where-Object joules -gt 0)
    $available = if ($powered.Count) { $powered[0].joules * ($circuit.batteries.Count - [array]::IndexOf($circuit.batteries,$powered[0])) } else { 0 }
    if ($null -eq $circuit.storedJ -or $null -eq $circuit.availableJ -or
        [math]::Abs($stored - $circuit.storedJ) -gt 1e-6 * $capacity -or
        [math]::Abs($available - $circuit.availableJ) -gt 1e-6 * $capacity -or
        $capacity -ne $circuit.capacityJ) { throw 'Battery totals disagree with ONI circuit readings.' }
    $lines = Invoke-Serial utilities_at @{x=$WireX;y=$WireY}
    $wire = $lines.lines | Where-Object kind -eq 'Electrical'
    if (!$wire -or $null -eq $wire.network -or $lines.seconds -ne $scene.seconds) { throw 'Missing electrical segment.' }
    $thermal = Invoke-Serial thermal_at @{x=$plant.x;y=$plant.y}
    if ($thermal.ambient.kelvin -ne $air.kelvin -or $thermal.ambient.element -cne $air.element -or
        $thermal.ambient.kg -ne $air.kg -or $thermal.seconds -ne $scene.seconds) { throw 'Thermal cell disagrees with fluids.' }
    foreach ($b in $circuit.batteries) {
        $site = Invoke-Serial worksite @{x=$b.device.x;y=$b.device.y;width=1;height=1} |
            Where-Object prefab -CEQ $b.device.prefab
        if (!$site -or $site.batteryJoules -ne $b.joules) { throw 'Battery differs from worksite.' }
        $at = @{x=$b.device.x;y=$b.device.y}
        $item = (Invoke-Serial tooltips_at $at).results | Where-Object { $_.entity.id -eq $b.device.id }
        if (!$item) { throw 'Missing battery status.' }
        $target = @{x=$at.x;y=$at.y;layer=$item.layer;id=$b.device.id}
        $buttons = @(Invoke-Serial user_actions $target)
        if (!$buttons.Count) { throw 'Missing battery actions.' }
        $badTarget = $target.Clone()
        $badTarget.id = $scene.duplicants[0].id
        Assert-ResourceError user_actions $badTarget '*Target changed*'
        $badButton = $target + @{index=$buttons[0].index;text='__wrong_button__';iconName=$buttons[0].iconName}
        Assert-ResourceError invoke_action $badButton '*unavailable or changed*'
        $temp = (Invoke-Serial thermal_at $at).buildings | Where-Object { $_.device.id -eq $b.device.id }
        if (!$temp -or $temp.material.kelvin -le 0 -or $temp.material.kg -le 0) { throw 'Missing battery temperature or mass.' }
    }
    $dupe = $scene.duplicants[0].id
    foreach ($person in $scene.duplicants) {
        if ($person.model -eq 'BionicMinion') { continue }
        $meal = Invoke-Serial meal_target @{dupe=$person.id}
        if ($meal.seconds -ne $scene.seconds -or $meal.dupe -ne $person.id -or $meal.observed.error) {
            throw 'Unexpected meal monitor state.'
        }
        if ($meal.target -and $meal.target.prefab -in $meal.forbidden) {
            throw 'Food sensor still has a forbidden candidate. Recheck after the next sensor update.'
        }
        Assert-ResourceError food_permission @{dupe=$person.id;food='__missing_food__';allowed=$true} '*discovered food*'
    }
    if ($SweepTarget -or $ClearCenter -or $BlockedCenter -or $DistantCenter) {
        foreach ($pair in @($SweepTarget, $ClearCenter, $BlockedCenter, $DistantCenter)) {
            if ($pair.Count -ne 2) { throw 'Provide the target and all three sweeper centers as x,y pairs.' }
        }
        $probe = {
            param([int[]]$center)
            $response = Invoke-Serial sweeper_reach @{x=$center[0];y=$center[1];toX=$SweepTarget[0];toY=$SweepTarget[1]}
            $distance = [Math]::Max([Math]::Abs($center[0]-$SweepTarget[0]),[Math]::Abs($center[1]-$SweepTarget[1]))
            if ($response.seconds -ne $scene.seconds -or $response.distance -ne $distance -or
                $response.pickupRange -le 0 -or $response.inRange -ne ($distance -le $response.pickupRange)) {
                throw 'Sweeper range or clock disagrees.'
            }
            if ($response.preview -and ($null -ne $response.cachedReachable -or $null -ne $response.armId -or
                @($response.loose | Where-Object { $null -ne $_.eligibleForArm }).Count)) {
                throw 'Preview reported live arm state.'
            }
            $response
        }
        $clear = & $probe $ClearCenter
        $blocked = & $probe $BlockedCenter
        $distant = & $probe $DistantCenter
        if (!$clear.geometryReachable -or !$clear.lineOfSight -or !$clear.inRange -or
            !$blocked.inRange -or $blocked.lineOfSight -ne $false -or $blocked.geometryReachable -ne $false -or
            $distant.inRange -ne $false -or $null -ne $distant.lineOfSight -or $distant.geometryReachable -ne $false) {
            throw 'Sweeper reach differs from expected clear, blocked or out-of-range geometry.'
        }
        $visible = (Invoke-Serial tooltips_at @{x=$SweepTarget[0];y=$SweepTarget[1]}).results |
            Where-Object layer -eq 'Pickupables'
        $match = $clear.loose | Where-Object { $_.item.id -in $visible.entity.id -and $_.conveyable }
        if (!$match) { throw 'Target must contain a visible, conveyable loose item.' }
        $tile = Invoke-Serial region @{x=$SweepTarget[0];y=$SweepTarget[1];width=1;height=1}
        foreach ($entry in $match) {
            if ($entry.item.ambient -cne $tile.element -or
                ($tile.element -eq 'Vacuum' -and $null -ne $entry.item.ambientKelvin)) {
                throw 'Loose item atmosphere disagrees with terrain.'
            }
        }
        [pscustomobject]@{pickupRange=$clear.pickupRange;clear=$clear.geometryReachable
            blocked=$blocked.geometryReachable;distant=$distant.geometryReachable;loose=$clear.loose.Count}
    }
    if ($StorageX -ge 0 -or $StorageY -ge 0) {
        $pos = @{x=$StorageX;y=$StorageY}
        $stock = Invoke-Serial storage_at $pos
        $before = @($stock.stores.items)
        if (!$stock.choices.Count -or !$before.Count -or $scene.seconds -ne $stock.seconds) {
            throw 'Need a nonempty filtered storage building.'
        }
        $query = $pos + @{id=$stock.id;tag='__unsupported_storage_filter__';accepted=$true}
        Assert-ResourceError storage_filter $query '*discovered tag*'
        $query.id = $dupe
        $query.tag = $stock.choices[0].tag
        Assert-ResourceError storage_filter $query '*target changed*'
        Assert-ResourceError user_actions ($pos + @{layer='Contents';id=$dupe}) '*Target changed*'
        $loose = Invoke-Serial loose_at $pos
        if ($loose.seconds -ne $scene.seconds -or @($loose.loose | Where-Object { $_.item.id -in $before.id }).Count) {
            throw 'Stored item also appeared as loose or time changed.'
        }
        Assert-ResourceError relocate ($pos + @{id=$before[0].id;toX=$WireX;toY=$WireY}) '*Target changed*'
        foreach ($food in $before | Where-Object { $null -ne $_.kcal }) {
            $buttons = @(Invoke-Serial user_actions ($pos + @{layer='Contents';id=$food.id}))
            if (@($buttons | Where-Object { $_.available -and $_.iconName -eq 'action_control' }).Count) {
                throw 'Stored food unexpectedly offered a move action.'
            }
        }
        $again = Invoke-Serial storage_at $pos
        if (($again | ConvertTo-Json -Depth 12 -Compress) -cne ($stock | ConvertTo-Json -Depth 12 -Compress)) {
            throw 'Rejected filter changes altered storage.'
        }
        foreach ($s in $stock.stores) {
            $mass = ($s.items.kg | Measure-Object -Sum).Sum
            if ([math]::Abs($mass - $s.storedKg) -gt 0.001 * (1 + $s.items.Count)) { throw 'Stored mass mismatch.' }
            foreach ($item in $s.items | Where-Object { $null -ne $_.freshness }) {
                if ($null -eq $item.freshnessDeltaPerSecond -or $item.preserveKelvin -le 0 -or
                    $item.rotKelvin -lt $item.preserveKelvin) { throw 'Missing food spoilage readings.' }
            }
        }
    }
    Assert-ResourceError critter_diet @{critter=$dupe} '*No visible creature*'
    Assert-ResourceError plant_status @{plant=$dupe} '*No visible harvestable plant*'
    Assert-ResourceError fluids @{x=0;y=0;width=33;height=1} '*width*'
    $end = Invoke-Serial observe
    if (!$end.paused -or $end.seconds -ne $scene.seconds) { throw 'Simulation advanced.' }
    [pscustomobject]@{seconds=$end.seconds; animals=$animals.Count; crop=$plant.prefab; atmosphere=$air.element
        circuit=$circuit.circuit; batteries=$circuit.batteries.Count; consumers=$circuit.consumers.Count
        storedJ=$circuit.storedJ; availableJ=$circuit.availableJ; capacityJ=$circuit.capacityJ}
} finally { Close-Client }
