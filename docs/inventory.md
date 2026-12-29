# Compare installed ONI systems with a running colony

Use this when a game update or a mod changes what the editor or an agent can see. Start with the exact ID of the missing item, diagnostic, machine or job. A label can change with language, and several prefabs can share the same element.

## Capture the evidence

Run from the repository root in PowerShell 7.2 or later with the .NET 10 SDK and a local game installation. Set `ONI_INSTALL` to the game root if needed. Use a new output folder each time. The reports stay under the ignored `artifacts` directory.

```powershell
dotnet build src/OniSave.Probe -c Release
& ./src/OniStudio.LiveMod/package.ps1
& ./src/OniSave.Probe/Export-OniInventory.ps1 -OutputDirectory artifacts/offline
```

The offline export reads the two installed game assemblies, the release mod and the server's `tools/list` response with `--live --no-watch`. This lists live capabilities even with ONI closed. The server exposes additional snapshot tools when started with `--save`.

For a live comparison, [connect the mod](../src/OniStudio.LiveMod/README.md#choose-access) and load a colony. Pause to keep the same simulation time across requests. Pick registry field names from `runtime_inventory` if your build differs.

```powershell
& ./src/OniSave.Probe/Export-OniInventory.ps1 -OutputDirectory artifacts/colony -Live -Registries ChoreTypes,ChoreGroups,Skills
$report = Get-Content artifacts/colony/coverage.json -Raw | ConvertFrom-Json
$report.concreteTypes.diagnostic.observed
$report.concreteTypes.diagnostic.unobserved
$report.runtimeOnlyTypes
```

For installed definitions alone, omit the mod and server build. The probe opens a new file and refuses to replace an existing export.

```powershell
New-Item -ItemType Directory -Force artifacts | Out-Null
dotnet run --project src/OniSave.Probe -c Release -- --inventory artifacts/definitions.json
```

## Read the reports

| File | What it establishes |
| --- | --- |
| `installed.json` | Module IDs, type definitions, direct base types and interfaces, declared CLR events and numeric `GameHashes` from assembly metadata. Categories follow inherited contracts. The scan does not execute game initializers. |
| `tools.json` | Schemas and read-only hints advertised by this MCP executable. A listed command can still fail on a particular game version or screen. |
| `runtime.json` | Loaded game, host and handler module IDs, DLC, prefab and building counts, public `Db` resource sets, diagnostic registrations on discovered worlds and state machines observed on living duplicants. |
| `registries.json` | Optional resource IDs, types, disabled flags and indices for requested fields. Re-read the registry after reconnecting. |
| `coverage.json` | Counts of nonabstract declarations by overlapping category, types directly referenced by the compiled mod, observed and unobserved type keys in the three sampled groups, types outside the scanned assemblies and read/write tool names. |

Type keys include the assembly name, namespace, nested types and generic arity. Closed generic instances share the definition's key. Two registry fields can resolve to one type. One config can register several prefabs. Avoid dividing these counts to claim a percentage of gameplay coverage.

A game module ID mismatch stops the comparison before writing `coverage.json`. Check which installation launched the game and whether an update landed while it was running. A development host can differ from the compiled release and from its own hot-loaded action handler. Check `sameHostBinary` and `sameHandlerBinary` before attributing a live result to a package.

`activeDlc` comes from the process. `saveDlc` preserves the current save's list. `effectiveDlc` checks each ID in their union through ONI's current-save predicate, which also handles content-only packs.

`bridgeMembers` lists member names referenced directly in mod metadata. A null list means the probe had no bridge input. An empty list means no direct member reference was found. Reflection, inherited members, shared APIs and mod patches can expose functionality without one. The unclassified definitions remain in the full index. An unobserved machine may simply have no living owner in the current colony.

## Investigate a job

Use the [chore queries](../src/OniStudio.LiveMod/README.md#inspect-a-job) to compare the current driver, most recent search, and last search that found work. For a specific obstacle, record a target and dupe ID, confirm the condition with a second game surface such as `routes_to`, `training`, `supplies` or `tooltips_at`, change one thing, and observe another search. Verify assignment and completion separately. A new order can replace a chore ID at the same target.

The integration checks read a paused colony. The inventory test needs a living dupe with a recent visible global chore failure on a world with the trapped diagnostic. Pick an ID from `observe` with `-Dupe` when necessary.

```powershell
& ./tests/Test-OniInventory.ps1
& ./tests/Test-OniDiagnostics.ps1
```

Keep exports local. For [inventory reports](https://github.com/SaltyPatron/OniStudio/issues/3) or [chore investigations](https://github.com/SaltyPatron/OniStudio/issues/4), share the build, relevant DLC, affected IDs, expected behavior, observed result and a minimal reproduction. Remove colony names, paths and private data.

## Check a resource reading

Use a paused test colony with an organic duplicant, a cultivated plant, a visible creature with a calorie monitor and a completed wire connected to a battery. Set `$wireX` and `$wireY` to the wire's global coordinates. The test compares readings at one simulation time, including plant light and atmosphere, critter diets, thermal data, physical wires, battery charge and capacity. It also sends deliberately invalid requests to check rejection of stale targets, changed buttons and unsupported values.

```powershell
$checks = @{WireX=$wireX; WireY=$wireY}
& ./tests/Test-OniResources.ps1 @checks
```

The default server is `artifacts/McpTool/OniStudio.Mcp.exe`. To check an extracted server, pass `-Server` with its executable path. Include only optional checks for which the colony has the required setup.

| Parameters | Preparation and evidence |
| --- | --- |
| `-StorageX`, `-StorageY` | Choose a nonempty building with a filter. The test compares stored mass with the item sum, checks spoilage fields where available and verifies rejected changes left storage intact. |
| `-SweepTarget`, `-ClearCenter`, `-BlockedCenter`, `-DistantCenter` | Pass all four as PowerShell `x,y` pairs. Choose visible conveyable debris and centers with a clear path, an obstruction inside range and a position outside range. Test actual delivery separately. |
| `-FeedingCritter`, `-DiningDupe`, `-AfterEvent` | Choose an observed animal, one or more observed duplicants, or both. Provide the event cursor from just before registration. Each observer must still be active with at least one meal. |

For a [meal trace](live-play.md#find-out-where-the-food-went), pause and read `events` through its latest page. Save the final `next` as `$cursor`. Start fresh observers with `track_feeding` and `track_meals` before pickup. Record the active chore's source and portion during play, then pause after the meals. Replace the variables below with IDs from this session.

```powershell
& ./tests/Test-OniResources.ps1 @checks -AfterEvent $cursor -FeedingCritter $critterId -DiningDupe $dupeId
```

The test rejects incomplete event history, missing source or portion IDs on a duplicant meal, and differences in meal count or kcal by food. Compare the IDs to the observed chore independently, especially when a portion splits from a larger stack. Preserve any gap in the report. Stop the observers with `enabled=false` after collecting their totals.
