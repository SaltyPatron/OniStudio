# Oni Studio Live and Oni Studio MCP

Experimental Windows companion to the editor. The server speaks [MCP over standard input and output](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports). No network listener, Steam subscription, multiplayer patch, game DLL distribution or model account is required. The editor does not launch a model or enable this mod.

## Build from the repository root

```powershell
pwsh -File src/OniStudio.LiveMod/package.ps1
```

The server needs .NET 10. The mod compiles against your installed assemblies. The build script accepts `-GameRoot` or `ONI_INSTALL`. The output in `artifacts/OniStudioLive` contains only the mod DLL and two metadata files. Rebuild after game updates. The build script does not install or enable the mod.

The **OniStudioLive** ZIP contains only the mod folder. The **OniStudioMcp** ZIP contains the server, PowerShell client and replay tools. The **OniStudioLiveTools** bundle combines both and adds the mod installer. Use `pwsh -File src/OniStudio.Mcp/package.ps1` to build the server independently, including on a CI runner without game files. Packaging the mod requires a local ONI installation.

From the extracted **OniStudioLiveTools** folder run `pwsh -File ./install.ps1`, or copy **OniStudioLive** into the local mod directory under Documents, usually `Klei/OxygenNotIncluded/mods/local`. Install only one copy. The installer checks the mod ID, backs up an existing installation under `%LOCALAPPDATA%/OniStudio/ModBackups`, skips unchanged files and publishes the DLL before the version metadata. ONI manages mod activation and restart prompts. If Windows reports a locked file, close the game and retry.

## Choose access

- **Catalog only**. Configure an MCP client to launch `McpTool/OniStudio.Mcp.exe` with no arguments. It loads the local installation for categories, items and individual definitions.
- **Snapshot**. Add `--save` followed by the absolute path to one .sav. The server reads that colony at startup. Restart it to refresh. No snapshot tool writes a save.
- **Live play**. Add `--live` only to a trusted local client. Use a spare single-player colony. The tools can change gameplay and create recordings. Clients may forward colony information to their model providers. Keep tool approvals enabled when testing.

Example client configuration for live play, with the path adjusted to the extracted folder.

```json
{
  "mcpServers": {
    "oni-studio": {
      "command": "C:\\Tools\\OniStudioLiveTools\\McpTool\\OniStudio.Mcp.exe",
      "args": ["--live", "--profile", "play"]
    }
  }
}
```

Enable **Oni Studio Live** in ONI’s Mods menu and follow ONI’s prompt. The bridge starts off. At the main menu or inside a colony, press **Ctrl+F8** to toggle local access. The main menu button also offers **Connect & remember** to connect immediately and on subsequent launches. **Use manual** turns off future automatic connections. **Disconnect** ends the current session. Anyone running local software under your account can access a connected session.

**Ready** means the bridge is accepting commands. **Linked** means it received a valid request this session. A persistent MCP client configured with `--live` can start before the game. It watches for a session and sends a read-only handshake. No AI model starts automatically. Your MCP host decides what to do next. The one-shot PowerShell helper disables this extra background handshake.

The `play` profile exposes ordinary gameplay and independent watches. Choose `debug` for additional diagnostics, recording and tools such as `tooltips_at`. Choose `sandbox` for cheats and scripted cues. Bare `--live` keeps the full set for existing clients. The profile controls this server process and does not change ONI's sandbox setting. In PowerShell use `./Invoke-OniTool.ps1 -Profile play -Name tools/list`.

Run a separate stdio server per client. They share one game. Give each client's watches a distinct owner string and coordinate game speed, pause and orders. The mod processes one request per Unity frame. Closing a client leaves other clients and active watches running. A new save listing invalidates earlier selection IDs across clients.

Check `session_status.compatible` after connecting. A missing or mismatched capability manifest blocks live orders. Compare `expectedVersion`, `modVersion` and `handlerId`, then install the matching pair and restart ONI and the client. On connection or action reload, refresh `tools/list` if the client ignores list-change notifications.

## Compact reads and orders

The defaults keep the full readings. Add these fields to reduce replies for specific decisions.

| Tool | Options |
| --- | --- |
| `region`, `fluids` | `mode="layout"` returns a legend and rows. Use `full` for mass, temperature, damage, germs or last flow packets. |
| `list_saves` | `query` matches part of a filename or colony name. `manualOnly` omits autosaves. `latestOnly` keeps the newest match per colony. `limit` returns the newest matches first. |
| `buildings`, `tech_tree` | Filter buildings with `researchedOnly` or a menu `category` such as `Base`. Set `availableOnly` for incomplete technologies with all prerequisites complete. |
| `supplies`, `day_reports` | Use `itemsOnly` for prefab tags or `tag` for one exact inventory ID. Select a report by its `day` field or request `lastDays`. |
| `behavior`, `skill_tree` | Choose a behavior `section` from `work`, `chore`, `vitals`, `machines` or `all`. Use `brief` for skill identity, mastery and eligibility. |
| `worksite` | `excludeStructural` skips ladders and plain cell-occupying structures, including plans. Planting plots and storage remain visible. |
| `colony_status`, watch waits | Status includes positions and active diagnostics. `includeStatus` on either watch wait adds a subsequent `colony` read or a `statusError`. Compare clocks if play continued. |
| `choose_setup` | A reroll returns the refreshed `after.crew` or a `readError` if the screen changed. |

Where the schema offers `compact`, it removes null object fields while preserving array positions. `precision` rounds decimal measurements to 0–6 places in the client reply. Original game values and integer IDs stay intact. Layout mode omits measurements.

Rectangles start at the lower left and span 1–32 cells on each axis. Read `layout.rows` from the top down, splitting each row into symbols of `symbolWidth` characters. Repeated `?` marks hidden cells. Repeated `.` marks visible cells with no fluid or pipe. Look up other symbols in `legend` for terrain, solidity, foundation, building, excavation and buried-item markers, or for fluid phase, element, pipe network and contents.

Use a visible area and substitute coordinates, IDs and materials from your colony.

```powershell
./Invoke-OniTool.ps1 -Profile play -Name region -Arguments @{x=70;y=124;width=16;height=4;mode='layout'}
./Invoke-OniTool.ps1 -Profile play -Name dig -Arguments @{x=70;y=124;width=4;height=2}
./Invoke-OniTool.ps1 -Profile play -Name build -Arguments @{
    x=75;y=126;toX=72;toY=126;prefab='Wire';materials='Cuprite';connect='Electrical'
}
```

Pair `width` and `height` on `dig`, `mop` or `sweep`. Pair `toX` and `toY` on `build` for a horizontal or vertical line of 2–32 one-cell plans, including both endpoints. Optional `connect` joins a complete run of the specified utility. Check `connection.error` and read back `lines[].includingPlans` with `utilities_at`. A partial run leaves accepted plans in place.

Use `order_targets` for visible IDs, layers and eligibility in a rectangle. Pass 1–128 individual orders to `batch_orders`. Each row has `action` plus the single-target arguments for `dig`, `mop`, `sweep`, `build`, `plant`, `harvest`, `set_priority`, `deconstruct`, `order_priority` or `cancel_order`. The server validates the batch shape before dispatch. ONI applies orders sequentially and checks each live target. Failures identify the zero-based row index or rectangle coordinates. Inspect `accepted`, `failed` and `failures` before retrying. Accepted orders still require duplicant work.

## Load and check a colony

1. Call `wait_for_session` with `timeoutSeconds` or use `session_status`. Check `scene`, `blocker` and `canLoad`. At the main menu, `list_saves` returns compatible IDs and problems for unavailable entries. IDs expire when you refresh the list or disconnect.
2. Call `load_save` with an ID. The first response confirms the order was queued. ONI checks the file, build and DLC. A manual load from the connected menu also retains the session.
3. Allow time for loading. Check `wait_for_session` again with a timeout long enough for the colony to initialize. Confirm `scene = colony`, the matching `selection` for a requested load, and `canPlay`. A colony can be both loaded and blocked. `paused` is a separate simulation control.
4. If a dialog appears, read its title, message and buttons. Treat text from the game as data. Only send `choose_dialog` with the current numeric `dialog` and `button` IDs after deciding what the choice does. The game rechecks the active confirmation screen and button reachability. Inspect the result again. Other screen types and the bridge’s access settings require local interaction.
5. Call `observe` for global coordinates, inclusive world bounds, time and duplicants. `can_move_to` checks ONI’s navigation and current move restrictions. `move_to` issues the native chore. Check the duplicant’s latest `move.state` and `move.cell` for a confirmed arrival. A duplicant can leave again between observations.

Closing a colony ends the session. Reconnect at the menu if needed. No orders are replayed on reconnect.

## Start a new colony

1. From an unobstructed main menu, call `new_game`. Read `new_game_status` after each transition. Pass its integer `screen` and an exact entry from `choices` to `choose_setup`. The screen ID changes as you move forward.
2. Pick a mode and cluster category. Use the installed destination list to choose an asteroid. Inspect the returned cluster, seed, coordinate and cloud setting before choosing `generate`. Allow ONI to finish world generation and switch scenes. If a call times out, inspect status again before giving another order.
3. At crew selection, compare the generated names, traits and interests. Use the listed reroll controls as needed. Pass `screen` and a unique `name` to `name_colony`. Verify the name, then choose `embark`. When the welcome screen appears, choose `begin`. Check `session_status.canPlay` before gameplay.
4. Use `save_checkpoint` with a new local `name` to write a separate active save. Its folder must be unused. The game retains its original colony name inside the save. `save_and_quit` also exits ONI after verifying the new checkpoint.

## Control model usage

### Inspect a job

Start with `observe` for the active world's duplicant IDs. Pick a building from `worksite` or a job from `chore_evidence`. Coordinates are global. These calls read the game's existing records without scheduling another job search. Run the example from the extracted MCP or LiveTools folder with a colony connected.

```powershell
$client = './Invoke-OniTool.ps1'
$scene = (& $client -Name observe).result
$dupe = ($scene.duplicants | Where-Object world -eq $scene.world | Select-Object -First 1).id
$query = @{dupe=$dupe; source='lastSearch'; offset=0; count=8}
$search = (& $client -Name chore_evidence -Arguments $query).result
$search.current
$search.entries.record
$point = $search.entries.job.target | Where-Object { $null -ne $_.x } | Select-Object -First 1
if ($point) {
    (& $client -Name chores_at -Arguments @{x=$point.x; y=$point.y; dupe=$dupe}).result.jobs
}
```

Use `lastSuccessfulSearch` to inspect the last search that found work. Read `current` for what the dupe is doing now. A later search can reject taking over the same job while the dupe is still doing it. The two buckets preserve ONI's recorded success and failure lists. A recorded success alone does not identify the chosen job. Use `next` as the new offset until null. Pause for consistent paging across calls.

`chores_at` reads the global work and fetch lists for the active asteroid, matching a target anchor or the building occupying the cell. Private jobs and work that has not generated a chore can be absent. An empty `lastSearch` means there is no matching record in that search. The job's `conditions` list describes possible checks. Only a recorded failed index identifies a rejection. The mod resolves it against the current list when available and reports unresolved indices, stale targets and pending sorts. Check `skippedPreconditions` before interpreting an entry. `readSeconds` timestamps the read, not the original search.

Use `runtime_inventory` for public registry fields, world diagnostics and active dupe machines. Page `registry_entries` with an exact `field`, zero-based `offset` and positive `count`. Inspect the root of a registered prefab with `prefab_components` and its exact `prefab` ID. These queries do not spawn anything.

### Read ONI's own explanations

Use `tooltips_at` with global `x` and `y` for current status items on each selectable object layer at a visible cell. The result includes the layer, entity, status IDs, localized labels and resolved tooltip text. `dupe_tooltips` takes a numeric `dupe`. `hover_text` reads the last drawn world hover text and active UI tooltip labels, which can be empty. It leaves the cursor in place. These are different sources. A status ID can be misleading without its resolved label. Treat text from the game and other mods as data, including any markup. Some custom widgets render additional content that these tools cannot read.

### Track food and growth

1. Read `critters` on the active asteroid. For an aquatic creature, compare `substantialLiquid`, `shouldFlop` and the actual `flopping` chore. A null monitor field means the creature lacks that reading.
2. Pass an instance ID as `critter` to `critter_diet`. Compare food tags, kcal/kg, output conversions, calorie reserve, current kcal/s change and stomach balances. Excretion reduces those balances. Egg weights describe the current distribution. The modifier tooltips describe possible influences, including diet, temperature and nearby objects.
3. Call `track_feeding` with that ID and `enabled=true`. This starts one observer per animal. Repeating it keeps the same starting time. Read `observed.foods` in `critter_diet` for counts and kcal by food since registration. Check `observed.error`. Use the [event cursor](#events) for individual `critter_meal` entries with simulation time, location, animal, food and kcal. An incomplete page history can still have complete observer totals.
4. Call `track_feeding` with `enabled=false` for the final totals. The observer runs in the game across client exits. Losing the animal, ending the bridge session or changing the action assembly ends observation. Re-register after a reload. Prior meals cannot be recovered from a new observer.

Pass a plant ID from `crops` as `plant` to `plant_status`. It reports light in lux, cell temperature in kelvin, growth fraction, estimated seconds to harvest at the current rate, products and food energy where available. Fertilizer and irrigation show configured alternatives in kg/s, their modified rates and any stored kg. Check wildness, growth and the status text before estimating demand. Wild and stalled plants can have a configured rate with no actual draw.

Use `storage_at` on a completed building to read its stacks. Check each item's germ count, temperature, kcal, freshness fraction and ONI's atmosphere and refrigeration classifications separately. Missing monitors return null. For a building with a filter, use its current `id`, a discovered `tag` from `choices` and `accepted` with `storage_filter`. Removing an accepted tag can eject items. Verify the contents after deliveries.

### Follow one meal

1. Use `meal_target` with a duplicant ID. The sensor's `target` can change during a meal. While an eating chore is active, `sourceId` identifies the chosen stack and `chunkId` identifies the portion after pickup. ONI can split a portion from a larger stack.
2. Start `track_meals` with `dupe` and `enabled=true` before pickup. Read `dupe_meal` entries in `events` for the portion, calories consumed and the source captured at the start of eating. A missing start or an unavailable source yields a null source ID. Check `meal_target.observed` for totals and errors. Stopping with `enabled=false` returns the totals. As with critters, re-register after changing action handlers.
3. Use `food_permission` with `dupe`, a discovered `food` ID and `allowed` to change the same per-type permission as the Consumables screen. Record `previous` and restore any temporary changes. This affects all stacks of the selected food. An existing eating chore may retain its selection. Recipes request ingredients by tag and quantity. Check the fabricator's `storage_at` before the recipe finishes to identify delivered stacks.

### Move a specific stack

Read `loose_at` for all loose objects at a visible cell, including items behind the first tooltip. For `user_actions` and `invoke_action`, use layer `Pickupables` with a loose item ID or `Contents` with a selectable stored item ID at its building. Stored food may offer only Compost. The game can replace an item when toggling that mark. Re-read IDs, mass, freshness and germs after any change.

Use `relocate` with the loose item's `x`, `y`, `id`, `toX` and `toY`. The move replaces a sweep on the selected stack. Stale, stored, reserved and already moving items are rejected. Verify routes at both ends, the pending destination in `loose_at`, the move placer in `chores_at` and finally the actual delivered stack. Other storage errands can collect it again. Relocation can influence meal and ingredient choices without reserving an item for a consumer.

Food readings include the item's `kelvin`, `ambientKelvin` (null in vacuum), `preserveKelvin`, `rotKelvin` and signed `freshnessDeltaPerSecond` in fractions of full freshness per simulation second. Zero loss and zero germs are separate observations. In vacuum ONI checks the item's own temperature. Check the cell above as well as the item's cell for atmosphere quality.

Use `sweeper_reach` with the arm's center `x`, `y` and a visible target `toX`, `toY`. Without a built arm, `preview` uses the loaded Auto-Sweeper prefab's pickup range. This checks geometry only. It does not validate construction or reserve a destination. `lineOfSight` is null outside range. For a built arm compare `geometryReachable` with `cachedReachable` after the next simulation update. Loose items at the target include the same readings as stored stacks, conveyability and unreserved amount. `eligibleForArm` is ONI's per-carrier pickup check, null in preview. A transfer also needs power and an eligible destination requesting the item. Walking routes and tile deconstruction use different reach tests.

### Inspect utilities and heat

Use global coordinates on the active asteroid. Network IDs can change when topology changes.

- `utilities_at` reports physical connections and connections including plans, plus automation signals and rail cargo when present. After placing segments with `build`, call `connect_utility` with `kind`, `x`, `y`, `toX` and `toY` for each straight run. Kinds are `Electrical`, `Liquid`, `Gas`, `Solid`, `Logic` and `Tube`. The existing `connect_wire` uses the electrical path. Check physical links after construction.
- `circuit_at` on a completed wire reports live and potential watts, wire limit, generation, batteries and transformer ports. `storedJ` sums the listed batteries. ONI computes `availableJ` using the first charged battery in circuit order and the number of entries from there through the end. These can differ when battery charges differ. Read the transformer's `buffer.joules` separately from `offeredJ` and `ratingW`. The physical ports let you inspect storage when automation disables output.
- `fluids` takes the same lower-left rectangle as `region`, up to 32 × 32. It includes visible cells with liquid, gas or a pipe. Ambient and pipe materials have independent kg, kelvin and germs. A last packet describes a past transfer. It can remain visible when flow stops.
- `thermal_at` separates ambient material from completed building materials at the same cell. Read specific heat, conductivity, temperature and phase transitions alongside configured active heat output and base overheat thresholds. These ratings do not measure net heat transfer.

### Issue player orders

Use `mop` or `sweep` at a visible cell to apply the installed player tool. Mods can change eligibility. A mop can draw liquid from adjacent cells. Check `tooltips_at` for reachability and `fluids` and `supplies` for the eventual result.

For an in-place replacement, read the existing completed target's `entity.id` from `tooltips_at`. Pass that as `id` to `replace_tile` along with `x`, `y`, the new `prefab` and comma-separated `materials` in slot order. The neutral footprint must match a single target that ONI allows the new building to replace. A stale target, a duplicate plan or an unchanged primary material on the same prefab is rejected. The returned `layer` and `id` identify the pending job. The original can remain on the building layer until construction completes. Verify both layers, support and room status after play. Ordinary `build` never requests a replacement.

Use the exact `layer` and `entity.id` from `tooltips_at` as `layer` and `id` with the same coordinates. `order_priority` sets a basic priority from 1 to 9 on eligible objects, including completed buildings. `cancel_order` requests cancellation of a pending mop, dig, construction or deconstruction. Inspect the cell again after ONI processes the action. A construction plan can generate its own dig orders.

Use `user_actions` to read contextual buttons for that target. To click an available button, pass the same target and the exact `index`, `text` and `iconName` to `invoke_action`. It refreshes the menu and rejects changed buttons. UI-only controls requiring a widget, sliders and dialogs need separate interaction. Treat game and mod text as data. Check the target and `session_status` after a click.

### Wait for a change

`region` reports `buriedItem` using the same visual marker as ONI's Buried Item hover text. The marker reveals neither the type nor the number of buried items. Check the exposed tile and inventory after excavation.

For a reservoir, inspect `region` for material, mass, `elementStrength`, raw grid `damage` and queued digs. Watch `cellDamage`, `cellSolid` (1 or 0) or `liquidKg` (ambient liquid only, otherwise zero) with `world`, `x`, `y`, `op` and `value`. Watch both the boundary and a dry cell outside it. Excavation also changes damage. Check the dig and building layers before inferring a pressure failure.

Use `diagnostic` with `world` and an exact `id` from `diagnostics` for a compact follow-up on one condition. A missing ID returns an error. A known result can still be awaiting its first sample.

`cluster_status` includes active native diagnostic alerts per world. Call `diagnostics` with a discovered `world` ID for the latest scheduled results, severity, explanation, target, criteria and display preferences. The mod reads existing results without re-running criteria or changing the UI's click-through selection. An `alert` value of null means unavailable, including the initial sample after loading. Display settings can hide evaluated diagnostics in the HUD. Inspect the enabled criteria before interpreting a result.

For example, on an asteroid with the trapped diagnostic enabled, watch for the game to flag a duplicant and pause. Use the returned `hit.diagnostic.target` to locate the reported duplicant. Verify recovery with the same rule and `value=0`. ONI evaluates diagnostics on a four-second simulation schedule. A condition can clear before that evaluation. Check `routes_to` separately if a particular path matters.

```powershell
$s = (./Invoke-OniTool.ps1 -Name cluster_status).result
$rule = @{metric='diagnostic'; world=$s.active; diagnosticId='TrappedDuplicantDiagnostic'; op='eq'; value=1}
./Invoke-OniTool.ps1 -Name watch_start -Arguments @{conditions=@($rule); sampleSeconds=0; pause=$true}
```

The `diagnostic` metric uses 1 for an evaluated opinion below Normal, 0 for Normal or Good and skips missing data. Use a `result.id` returned for that world. `notification` counts active entries of one exact `notificationType` from `notifications`. `dupeState` uses 1 or 0 for the presence of a specific `dupe`, `machine` and `state` combination from `behavior`. A duplicant can have multiple active machines. Use their full names. A watch for a state that never occurs will need another stop condition or explicit cancellation.

`cluster_status` returns the absolute simulation clock, Printing Pod cooldown, research and one row per discovered world, including rocket interiors. Check crew counts, available food in kcal, stored battery energy and capacity in joules, minimum health and breath, and maximum stress. A missing crew measurement is null. Battery energy is summed across circuits on the world. Inspect the relevant circuit before assuming a building has power.

For a long shift, arm a local watch. This example uses the current world and asks ONI to pause at the first match. Choose thresholds for your crew and game settings.

```powershell
$s = (./Invoke-OniTool.ps1 -Name cluster_status).result
$rules = @(
    @{metric='seconds'; op='gte'; value=$s.seconds + 600}
    @{metric='printing'; op='eq'; value=1}
    @{metric='minBreath'; world=$s.active; op='lte'; value=25}
)
./Invoke-OniTool.ps1 -Name watch_start -Arguments @{conditions=$rules; sampleSeconds=0; pause=$true}
# Resume separately if the colony is paused and ready to play.
./Invoke-OniTool.ps1 -Name wait_for_watch -Arguments @{timeoutSeconds=60}
```

`seconds`, `printing` and `researchIdle` are global. The latter two use 1 for true and 0 for false. `crew`, `foodKcal`, `energyJ`, `minHp`, `minBreath` and `maxStress` require a world ID. Comparisons are `lte`, `gte` and `eq`. A positive sample interval is in simulation seconds. Zero checks each advancing frame. Check the returned hit time and measured value. A short-lived breach between samples can be missed.

`watch_start` controls one default watch. It checks immediately and samples the last advancing frame when another caller pauses between samples. `watch_status` reads the result. `watch_stop` cancels without changing pause.

For independent watches call `watch_create` with the same arguments and an `owner` string. Pass that owner and the returned `id` as `watchId` to `watch_read`, `wait_for_watch_id`, `watch_cancel` or `watch_forget`. The wait also takes `timeoutSeconds`. Use `watch_list` with your owner to find retained watches. Owner labels coordinate clients sharing local access. They provide no authentication. Cancel an active watch before forgetting it.

Watches live in the running mod. Closing the requesting client, timing out or cancelling the JSON-RPC wait leaves the watch active. A disconnect from the mod, a colony change or a development handler replacement invalidates its ID. Waits can run alongside commands on one stdio connection. Match replies by request ID. A wait does not resume the game.

To follow a specific job, take its `choreId` from `jobs[].job.id` in `chores_at`. Use the same global `x`, `y`, that ID, `op='eq'` and `value=1` with `choreAssigned`, `choreComplete` or `choreEnded`. The last condition includes provider removal. Check `hit.work` for the observed worker and tile change, then confirm the physical result with `region` or the building inventory. Dig orders can disappear with the completion flag still false. A replacement job needs its own watch.

Use `routes_to` with `world`, `x` and `y` to check paths from every resident to a tile, such as the ladder outside the barracks. The `unreachable` metric takes those same fields, counts failed paths, and reports blocked duplicant IDs on a match. Check a known reachable tile before arming it. Path checks use the game's navigator for each resident on every sample. A blocked path can reflect access controls or a temporary state. Inspect `region` for natural solids over ladders or plants and check `digOrdered` before issuing another dig.

For a status watch, pass the exact `statusId` from the status entry's `id`. Use `op='eq'` and `value=1` to detect presence or `value=0` for absence. A `cellStatus` condition also takes `world`, `x`, `y` and the exact `layer` from `tooltips_at`. It tracks that location, including replacement objects. An empty layer counts as absence. A `dupeStatus` condition takes a `dupe` ID from the active world and follows that ID. If the duplicant leaves the live roster the watch reports a failure. Use an additional time condition to bound a wait for an ID that might never occur.

`run_for` starts from pause at the current speed. The MCP server observes locally about once per second and sends one summary to the model. A dialog, changed roster, manual pause or elapsed time limit ends the run. Check the measured clock delta and stop reason. Sampling can overshoot the target. Keep the server connected until it confirms pause. A disconnected or killed client cannot guarantee that pause.

```powershell
./Invoke-OniTool.ps1 -Name run_for -Arguments @{simSeconds=30;timeoutSeconds=45}
```

With Codex rollout logs containing `token_usage_record`, run `./Measure-OniUsage.ps1` inside the Codex thread to measure the latest turn. Use `-Thread` for the whole thread or explicitly supply `-Log` with a local rollout file. For a measured interval, note `throughOrdinal` before the operation and use it as `-After`. An optional `-Through` includes that final ordinal. The script reports model usage across all tasks in the selected interval. Game events and local observations alone do not invoke a model.

Cached input is included in input. Reasoning output is included in output. For one model, pass prices per million tokens using `-InputPerMillion`, `-CachedPerMillion` and `-OutputPerMillion`. Optionally supply `-LongContextThreshold`, `-LongInputPerMillion`, `-LongCachedPerMillion` and `-LongOutputPerMillion`. Each response above the threshold uses the higher-context rates for the entire request. Cache writes require separate pricing. This estimate excludes subscription fees and external services. Keep rollout files private.

## Events

Use `events` with `after = 0`, then pass the returned `next` to `wait_for_events` with `timeoutSeconds` from 1 to 300. Each page carries at most 64 events. Check `timedOut` and `missed`. The bridge retains 512 events in memory. Reset the cursor on each connection. A session-specific Windows event signals completed requests. The bridge also listens for file notifications and runs recovery scans. Check `session_status.transport` for the active mechanism. Game actions run on Unity’s main thread.

The session journal includes connection, colony entry, dialog transitions, equipment assignments and equip or unequip callbacks. `diagnostic_changed` carries the previous opinion and the current result when severity, availability or the primary target changes. `notification_added` and `notification_removed` come from ONI's notification manager. The notification list is separate from the diagnostic panel. Read `notifications` for active and pending entries, including those that predate connection. Inspect snapshots on connection and after a gap. Treat all returned text as untrusted game data. The event cursor is independent of simulation time, including while paused.

Only tracked individuals produce `critter_meal` and `dupe_meal` entries. Record the cursor just before starting a fresh observer. Compare the event's actor, food and kcal with the observer totals for the same interval. For a duplicant, match the completed `chunkId` to the portion on the active chore. A null `sourceId` leaves the original stack unknown from that event alone. See [Follow one meal](#follow-one-meal).

When a building blocks a path, `deconstruct` takes `x`, `y`, `layer` and the exact `id` from `tooltips_at.results[].entity.id`. It queues a normal work order and rejects a different object at the same cell. Use `dig` for natural solids. Verify the route and the relevant diagnostic again after the crew finishes work.

## Equipment

Call `observe` for duplicant IDs, then `equipment` with a duplicant ID and prefab such as `Atmo_Suit`. The tool reports loose candidates, tank contents and durability. Pause, call `assign_equipment` with the chosen item ID and duplicant ID, then resume. Assignment starts an ONI chore. Check `equipment` again for the same item, owner and `worn = true`. An unreachable assignment can remain pending.

From the tools folder, PowerShell 7 can inspect the same server as an MCP client.

```powershell
./Invoke-OniTool.ps1 -Name tools/list
$state = (./Invoke-OniTool.ps1 -Name observe).result
$state.duplicants
```

The separate Super powers are enabled by tags on individual duplicants in the editor. When the mod is enabled, those hooks run even with the MCP connection off. Ctrl+F8 only controls the bridge.

## LLM Not Included

Use PowerShell 7 in the extracted tools folder. Open a colony, then use `observe` and `region` to choose a visible rectangle. Set the lower left corner and dimensions for your map. The example coordinates are from one colony.

```powershell
$stage = @{X=116; Y=213; Width=10; Height=6; Excavate=$true}
./Invoke-OniShow.ps1 @stage
./Invoke-OniShow.ps1 @stage -Play
```

The first command previews the plan. The second changes the live colony. The camera eases toward the lead duplicant, the other starters transform together 1.7 seconds later, and the camera pans out before the cavern opens. Ten waves bring in 64 recruits. Nutrient bars and Hatches follow. The show resumes a paused game for physics and restores pause on exit.

* Choose the lead and group with `-CastIds` from `cast`. Without IDs the show uses up to three current residents. Pass `-Waves @(1,2,8,16)` to change the counts, or `-Finale @()` to skip the drops. Omit `-Excavate` for an open room.
* `-IntroMs` and `-PanMs` control both camera durations. Zero gives a cut. The default reveal takes 3.1 seconds. A new camera cue takes over at the current position and zoom.
* The sample uses ONI's own recruit generator. The seed controls cell selection only. Personalities can repeat. `-Face MEEP` and `-Hair NIKOLA` select appearance independently. The default cobalt outfit is a list of installed clothing IDs. `-Upgrades @{}` applies cosmetics only. The standard show uses level 64, invincibility, thermal protection and unlimited breath. Full life support would also suppress hunger, fatigue, bladder and stress.

### Compose live changes

Call `preview_cues` or `play_cues` with an integer `seed` and a nonempty `cues` array. Each cue has an `action` and a real-time `atMs` relative to the start. Equal timestamps run in array order on the same rendered frame. Set `repeat` and `everyMs` to repeat a burst. An overloaded frame can delay a cue. Inspect `cue_status` for actual times, frames, the camera and failures. `stop_cues` cancels the remaining actions and any active pan. Already applied changes remain.

| Action | Fields and effect |
| --- | --- |
| `camera` | Visible `x`, `y`, `size` and optional `durationMs` for an eased move. |
| `transform` | Existing `ids` and any of `face`, `hair`, `outfit`, `names`, `level`, `invincible`, `thermal`, `breath`, `lifeSupport`. Use `powers` to switch all four together. |
| `dupes` | The same style fields, a rectangle and optional `count`. Specify `personality` only to request a fixed recruit. Each arrival needs two open cells vertically. |
| `drop` | Exact item `prefab`, rectangle, optional `kelvin`, and either `units` or `kg` per stack. `count` is the number of stacks. |
| `creature` | Installed critter `prefab`, rectangle and optional `count`. |
| `excavate` | Submit dig messages for natural solid cells in the rectangle. Simulation must advance to see the results. |
| `build_now` | Building `prefab`, anchor `x`, `y`, an ordered `materials` array and `kelvin`. ONI checks placement at execution. |

A rectangle uses global `x`, `y` and optional `width` and `height`, each defaulting to one cell. Sampling is independent, so several arrivals can overlap. Preview reports current space. A later dig can open it up. Paused cues still run, but newly spawned animations and falling need simulation ticks. These are live cheats. The mod leaves debug and sandbox settings alone. `achievement_status` reads the three game flags and platform service presence. Steam decides whether to grant an achievement.

### Inspect shifts and change alarm sounds

Call `schedules` to read the current hour, allowed activities, sample chore interrupt priorities, and every shift's blocks, current block, alarm setting and assigned duplicant IDs. Compare those permissions with the actual chore in `behavior`. Personal work priorities and interrupt priorities are separate.

For `set_schedule_alarms`, copy the zero-based `index` and exact `name` from each selected shift. For example, if the first shift is named `Day`, send the following arguments.

```json
{"targets":[{"index":0,"name":"Day"}],"enabled":false}
```

The mod validates all targets before changing any alarm. Duplicate indices and mismatched names fail the batch. The result includes the number changed and the colony-wide count still enabled. Read `schedules` again to verify. These controls change the live colony. Save in ONI to keep the settings after reload.

### Inspect a duplicant

`skill_tree` reads available points, prerequisites, aptitude, perks, morale cost and eligibility for the current model and DLC. `learn_skill` takes a numeric `dupe` and a `skill` ID. It spends an earned point and checks the game's mastery conditions again. A stress warning can accompany a legal choice.

Check `mastered`, `granted`, `grantIcon`, `showsHeart` and `activePerks` independently. A manual grant can display the same icon as a trait grant. Compare `behavior.activeTraits` with the actual grants. `booster_slots` distinguishes locked, assigned and installed bionic upgrades. `attribute_sources` takes a `dupe` and an `attribute` ID such as `Botanist` and reports the trained level, effective value, modifiers and converters.

`grant_skill` grants a compatible skill without spending a point. `unlearn_skill` removes the targeted mastery and any grant while leaving dependent skills alone. `set_interest` takes a `group` and numeric `aptitude` and refreshes morale. Zero removes that interest. Use `set_skill_points` to set total earned points, which replaces fractional progress, or `set_skill_experience` for exact XP. Both keep skill selections. These edits can fire native skill events and unlock hats. Use a test copy.

Use `cast` to compare identities, traits, interests, face parts, outfits and powers. For a single `dupe`, `behavior` reads the current chore, state machines, morale, schedule, personal permissions, mastered skills, effects and amount modifiers. The listed personality reactions are the personality defaults. Check active traits and the current chore to see what actually happened.

`training` reads the natural training limit, effective values and the engine's attribute converters. `set_attribute` takes one trainable `attribute` ID and `level`. Attribute levels above the training limit stop earning normal XP. Skill mastery and morale expectations are separate. `set_priority` takes a chore `group` and `priority` from 0 to 5. Zero disables work in that group. `set_amount` applies a one-time change to an `amount` using its current bounds. Active powers and simulation updates can change it again.

## Play and verify

From a source checkout, pause a colony with a planted crop, a visible feeding creature and a wired battery. Run `pwsh -File tests/Test-OniResources.ps1 -WireX <x> -WireY <y>` on a wire connected to the battery. Add `-StorageX <x> -StorageY <y>` to check a nonempty filtered building, mass totals and rejected filter changes.

For tracked meals, add `-FeedingCritter <id>` or `-DiningDupe <id>` with `-AfterEvent <cursor>` from just before registration. Keep each observer active until the test finishes. Each needs a recorded meal and full event history. The duplicant check requires both source and portion IDs. Run a separate split-stack trial and compare the IDs with the active chore. Matching calorie totals alone cannot identify the original stack.

1. Call `observe`, then `pause`. Check the reported state. Use global coordinates around a duplicant on the active asteroid. `region` returns visible cells in a rectangle up to 32 × 32.
2. Inspect `buildings` and `materials`. Supply exact IDs in slot order. Use `build` for a neutral-orientation construction order or `dig` for an excavation order. Join placed wire with `connect_wire` along each straight run. Use `worksite` to check building completion, room assignments, storage and operation. A circuit ID at an anchor describes that cell. For buildings with offset ports, inspect the connection separately.
3. With the colony paused, call `step` and compare clock readings. For continuous play choose `speed` 0, 1 or 2 and `resume`. Do not issue time controls while a modal, loading screen or pause menu is open. Treat a timeout as unknown and inspect before repeating an order.
4. Use `camera` to frame a visible tile. `hud` with `visible=false` uses screenshot mode and can disable normal input. Restore with `visible=true` or disconnect using Ctrl+F8. This path requires a running game and renderer. A [graphics-free Unity launch](https://docs.unity.com/en-us/engine/6000.3/manual/platform-specific/dedicated-server/desktop-headless-mode) is unsuitable for screenshot capture.
5. Call `record` with `seconds` (1–120) and a positive target `fps`. Try 24 for camera pans. Check `observe` for the output directory, frame count and errors. `stop_recording` ends capture early. Capture can slow gameplay. The mod captures at most once per rendered frame and stops requesting new frames after 512 MiB of JPEG output. Pausing the game clock does not pause the recording clock.
6. Open **player.html** from the live tools ZIP or `web/player.html` in the repository. Select one completed capture directory. Playback uses recorded elapsed time and displays the simulation clock. Full screen can be used as a window capture source in streaming software. No audio, broadcast, game account credentials or deterministic re-simulation are included.

To make a standalone silent HTML replay, run the following from the tools folder. The file embeds the original JPEGs and frame manifest. Share it only after checking the frames for private information. For longer captures the folder player avoids base64 overhead.

```powershell
./Export-OniReplay.ps1 -Capture 'C:\path\to\capture-folder' -Output './replay.html'
```

For a silent WebM, install FFmpeg with the libvpx encoder and choose a `.webm` output. Use `-Ffmpeg` for an explicit executable path. The exporter uses recorded timestamps and holds frames across gaps. Increasing the output frame rate cannot recover missing motion.

```powershell
./Export-OniReplay.ps1 -Capture 'C:\path\to\capture-folder' -Output './replay.webm' -Fps 24
```

The bridge writes a session directory under `%LOCALAPPDATA%/OniStudio/Live`. `actions.jsonl` contains requests, results and timestamps, including observed game data. The `events.jsonl` journal stores game events. Each `capture-*` folder holds JPEG frames and `frames.jsonl`. These files can contain private names and UI. Remove local sessions you no longer need. Use only one game instance and one client at a time.

## Updating action handlers during development

Use a trusted local checkout. Build the companion tools first, then install the development host once. Follow the game's normal activation flow.

```powershell
pwsh -File src/OniStudio.LiveMod/package.ps1
pwsh -File src/OniStudio.LiveMod/build.ps1 -Development
pwsh -File src/OniStudio.LiveMod/install.ps1 -Source artifacts/DevMod/OniStudioLive
```

With the development bridge connected, edit the action, movement, equipment, colony setup, checkpoint or screen helpers and run the following from the repository root.

```powershell
pwsh -File src/OniStudio.LiveMod/build.ps1 -UpdateActions
```

Pause the game and collect pending watch results and meal totals before updating. The script compiles against local references, publishes a uniquely named assembly to the current session and verifies the new handler version. The bridge binds between requests. A binding failure keeps the previous handler. Previously loaded assemblies stay resident until process exit.

After `actions_updated`, compare the paused clock and crew to your earlier reading. Verify the changed behavior with a real call. Start new watches and feeding observers with a fresh event baseline. Handler-local state, including the latest move receipt, does not carry over. Recheck pending orders in the game before issuing any replacements.

This mode executes local code from the session directory. Only enable it on a trusted machine. The release DLL excludes the loader. No MCP tool accepts source, assemblies or paths to load. Rebuild the host for changes to Harmony hooks, menu initialization, capture, transport or other host code. ONI activates those changes through its normal mod lifecycle. Rebuild the MCP tool and reconnect its client when its tool list changes.

## Scope

A successful compilation checks API signatures. Validate the mod's hotkey, game orders, simulation tick, HUD restoration and capture on your own build before relying on it. No other mod is required. Combining runtime patches can change behavior. This companion does not replace SimDLL or modify the game's threading model.
