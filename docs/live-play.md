# Supervise a live colony

Use a spare colony. [Install Live and connect the MCP server](../src/OniStudio.LiveMod/README.md#choose-access) from the same checkout. The portable save editor works independently. A server can advertise commands while the game is closed. Confirm `session_status` and a real `observe` reading before issuing orders.

Start paused. Note the ONI build, DLC, mods, world, simulation clock and crew. Use global coordinates on the visible asteroid. Keep a checkpoint before an experiment. A timeout leaves the outcome unknown, so inspect the target before retrying.

Use [compact reads and orders](../src/OniStudio.LiveMod/README.md#compact-reads-and-orders) for routine play. Launch each host with its own `--live --profile play` process. They share the colony and its clock. Delegate pause and resume to one operator and use distinct watch owners. For the detailed inspection and observer tools later in this guide, launch with `--profile debug` alongside `--live`.

To compare full and compact responses, run `./tests/Test-OniEfficientPlay.ps1 -X 104 -Y 208` from a checkout with a built server. Substitute the lower left of a visible area. The test decodes each map and compares its fields against the paused game, then reports UTF-8 bytes per stdio reply. `./tests/Test-OniConcurrentClients.ps1` advances a paused test colony for about two simulated seconds. It uses separate processes, an overlapping request ID, a watch wait and a resume order, then checks that the first client stays connected when the second exits.

## Watch a reservoir before digging

Inspect the pool floor and the layer supporting it with `region`. Check material, strength, damage, queued digs and adjacent liquid mass. Use `routes_to` to verify a repair route. A construction plan can add its own excavation. Review both layers in `tooltips_at`.

In PowerShell 7 from the extracted tools folder, set `$wallX` and `$wallY` to an intact boundary cell and `$dryX` and `$dryY` to a dry cell outside it. This example asks ONI to pause if the wall opens, water reaches the dry cell or 60 simulation seconds elapse. Resume separately when ready.

```powershell
$world = (./Invoke-OniTool.ps1 -Name cluster_status).result
$rules = @(
    @{metric='cellSolid'; world=$world.active; x=$wallX; y=$wallY; op='eq'; value=0}
    @{metric='liquidKg'; world=$world.active; x=$dryX; y=$dryY; op='gte'; value=0.01}
    @{metric='seconds'; op='gte'; value=($world.seconds + 60)}
)
$watch = (./Invoke-OniTool.ps1 -Name watch_create -Arguments @{
    owner='reservoir'; conditions=$rules; sampleSeconds=0; pause=$true
}).result
$key = @{owner='reservoir'; watchId=$watch.id}
$watch
```

Check that the state is `watching` before advancing the game. The 0.01 kg threshold is an example. Add a `cellDamage` rule above the measured baseline for an earlier warning. Damage can also come from digging. A watch samples advancing frames and can miss a transient change.

```powershell
./Invoke-OniTool.ps1 -Name wait_for_watch_id -Arguments ($key + @{timeoutSeconds=30})
./Invoke-OniTool.ps1 -Name watch_read -Arguments $key
```

A wait timeout leaves the watch active. Check `hit.metric`, `hit.measured` and the actual cells in `region` and `fluids`. Confirm which orders are still pending before cancelling any. After repairs, check the new boundary, remaining water, room membership and light at nearby plants. Use `watch_cancel` on a still-active watch, then `watch_forget` with the same `$key` when you have its result.

## Find out where the food went

Start with two readings of accessible supplies at known simulation times. Harvest, hauling, cooking, rot and feeding can all change what the pantry shows. Follow the actor and the item while they are still visible.

| Question | What to check |
| --- | --- |
| Could this critter eat it? | `critters` and `critter_diet` give the animal's current state and eligible diet. Check actual liquid and flopping state for aquatic creatures. Use `track_feeding` and `critter_meal` for food and kcal consumed. Egg weights are probabilities. |
| Will the crop replace it? | Use `crops` and `plant_status` for growing state, lux, temperature, fertilizer, irrigation and current harvest estimate. Recheck after changing a wall or door. Light sources can move or eat the harvest. |
| Did a dupe eat this stack? | Begin `track_meals` before pickup. Compare the active `meal_target.sourceId` and `chunkId` with the completed `dupe_meal` event. The sensor's `target` can change during a meal. A split gives the portion its own ID. Leave a missing source unresolved. |
| Did it reach a recipe? | Check the actual fabricator inventory with `storage_at` before production finishes. Verify the resulting output separately. An accepted move only queues a job. |
| Did it spoil? | Compare the item's `kelvin`, `freshness`, `freshnessDeltaPerSecond`, atmosphere, refrigeration and germs. In vacuum, `ambientKelvin` is null. Check the item temperature and the change in freshness over time. |

To [move a specific stack](../src/OniStudio.LiveMod/README.md#move-a-specific-stack), choose a loose item by ID and recheck its destination after hauling. A stored item can acquire a different ID when ejected. A box can also collect it again. Filters affect a tag and `food_permission` affects every stack of that type for one dupe. Neither reserves a portion. Record and restore temporary settings. A sweeper preview tests geometry. Verify delivery with a built arm, power and a requesting destination.

Use the [observer checks](inventory.md#check-a-resource-reading) before stopping tracking. Keep event cursors and totals within one observer lifetime. Start a new interval after a handler update or reconnect.

## Trace a utility problem

1. Start at the consumer's actual port. Read `utilities_at` for physical connections, connections including plans, network IDs and automation signals. Follow each segment to the source. Recheck IDs after rebuilding.
2. For power, use `circuit_at` on both sides of a transformer. Separate load and rating in watts from battery charge, available energy and transformer buffer in joules. Compare before, during and after an automation signal change with the load held fixed. Include a continuous-power control and account for battery losses.
3. For a pipe, use `fluids` along the route and `storage_at` at the destination. Compare the incoming packet, stored contents and output over time. A last packet can outlive flow. A zero germ count alone says nothing about the material or whether any liquid left the tank.
4. Use `thermal_at` to separate ambient and building material temperatures. Compare readings over a known interval to test a cooling design. Keep configured heat ratings separate from measured changes.

## Measure a run

Record the starting and ending clock, crew, resources and recognized rooms. Use the difference in simulation seconds for elapsed game time. A cycle label can describe a partially completed cycle. Checkpoint time and final observation time can also differ. Report a reload only after reopening the checkpoint.

For Codex logs with usage records, run these commands in the extracted tools folder at the two boundaries. Capture the first ordinal before play and the last one before preparing the report.

```powershell
$before = (./Measure-OniUsage.ps1 -Thread).throughOrdinal
# Play the measured interval.
$end = (./Measure-OniUsage.ps1 -Thread).throughOrdinal
./Measure-OniUsage.ps1 -After $before -Through $end
```

Report cached input, uncached input and output once each. Input already includes cached context. If the interval includes pauses, debugging, compactions or human orders, say so. Keep a narrower play window separate from the whole session. Report bridge reads, rejected probes, accepted orders and verified outcomes independently. A single model request can lead to many local checks.

See [#10](https://github.com/SaltyPatron/OniStudio/issues/10) for examples. Share aggregate numbers only. Game logs, model transcripts and captures can contain personal data.
