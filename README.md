# Oni Studio

Oni Studio is a portable Windows x64 save editor for Oxygen Not Included. It reads definitions and artwork from your installed game. You can edit a colony offline without installing a mod, setting up an AI client or uploading a save.

**[Find the editor ZIP on GitHub Releases](https://github.com/SaltyPatron/OniStudio/releases)** · [Preview notes](docs/releases/v1.1.0-preview.md) · [Report a problem](https://github.com/SaltyPatron/OniStudio/issues/new/choose) · [Roadmap](https://github.com/SaltyPatron/OniStudio/issues/1)

Look for **OniStudio-v1.1.0-preview-win-x64-portable.zip** on the releases page. Until the preview appears there, the [latest stable release](https://github.com/SaltyPatron/OniStudio/releases/latest) has an earlier feature set. The Live mod and MCP server have a separate [Windows preview](https://github.com/SaltyPatron/OniStudio/releases/tag/live-v0.1.13-preview).

| Tool | What it does | What you need |
| --- | --- | --- |
| [Oni Studio](#start-with-a-copy) | Open, edit, compare and save colonies offline | The portable Windows x64 editor and your installed game |
| [Oni Studio Live](src/OniStudio.LiveMod/README.md) | Run hooks, issue game orders, monitor conditions and record gameplay inside ONI | The local mod enabled in ONI and a local client to issue commands |
| [Oni Studio MCP](src/OniStudio.Mcp/README.md) | Give an AI client access to the catalog, a save snapshot or the running game over stdio | .NET 10 and an MCP host. Live play also requires the connected mod |

For live AI play, [download the **OniStudioLiveTools** bundle](https://github.com/SaltyPatron/OniStudio/releases/tag/live-v0.1.13-preview) and install its mod. Enable it in ONI and follow the restart prompt. Press Ctrl+F8 at the main menu or in a colony to connect. Configure your client to launch `McpTool/OniStudio.Mcp.exe --live`. The editor can stay closed. The editor ZIP contains neither companion.

The [companion preview notes](docs/releases/live-v0.1.13-preview.md) explain the standalone mod, the MCP server and the combined bundle. Use a matching pair for live control. The bundled installer backs up the previous local mod. The optional server needs the .NET 10 runtime.

Building from this branch? The [0.1.14 companion notes](docs/releases/live-v0.1.14-preview.md) cover compact maps, grouped player orders, tool profiles and version checks. These features require both components from 0.1.14.

## Check Workshop mods before launching ONI

Open **Workshop mods** in the sidebar or find it with **Ctrl+K**. Studio checks installed Steam mods at startup and when the editor regains focus. It flags read-only directories that can interrupt updates and compares installed filenames with the matching local Steam archive. You can scan while playing.

Close ONI, **Scan again**, select the repairs and review the counts before confirming. Studio clears read-only flags on the selected mod directories, restores missing files without replacing existing ones and backs up `mods.json` under `%LocalAppData%\OniStudio\Workshop\Backups`. If a healthy scan recorded a previous DLC selection, you can choose to restore it on recovery. Otherwise check the mod in ONI after launch. [How detection and repair work](docs/workshop-folder-errors.md)

## Start with a copy

Extract the portable ZIP and run `OniStudio.exe`. Compare the ZIP and executable hashes with `SHA256SUMS.txt` from the same release. Set `ONI_INSTALL` to a trusted local game folder if discovery misses your installation.

1. Open a spare colony using Ctrl+O. Keep an independent original, especially when using cloud sync.
2. Use Ctrl+K to find a workspace, prefab, building or duplicant. Ctrl+Shift+D compares current edits with disk. The summary covers recognized fields. It cannot explain every raw component change.
3. Ctrl+S creates a numbered `.edited.sav` when starting from a regular save. An already edited file can be replaced. Use Ctrl+Shift+S to choose a new name. Ctrl+N writes a separate file copy. Enable automatic backups in Settings for replacements.
4. Load the copy in ONI with the same mods and DLC. Check the colony, advance the simulation and save again before using it as your primary colony.

The writer stages and reopens each file, comparing the header and uncompressed body. An unchanged body reuses the original compressed stream. Skill cleanup and map reveal require explicit edits. A readable file can still contain invalid game state.

## Workspaces

**Overview** opens with your colony, the active asteroid and the destination for Ctrl+S. Pick a task to open its controls. Hover over an unavailable task to see why. Click the map preview to open the asteroid.

| Shortcut | Action |
| --- | --- |
| Alt+Home | Return to Overview |
| Alt+Left or Alt+Right | Go back or forward between workspaces |
| Ctrl+B | Collapse or expand the sidebar |
| Ctrl+K | Search tasks, categories, prefabs, duplicants and map objects. Try `Spawn =MushBar` or `Map =Headquarters` for an exact prefab |
| Ctrl+F | Focus local search or open the section picker. Opens the global finder where there is no local search |
| F1 | Filter the keyboard reference |
| F4 on the map | Show or hide the side panel |
| Ctrl+Shift+D | Review unsaved changes against disk |

- **Map and terrain** supports dragging, Ctrl-click groups, arrows, Shift+arrow for five cells, percentage alignment, precise coordinates and map undo/redo. The Step field controls the arrow keys and movement buttons. Hover over a move to check the destination. Warnings cover detected conflicts such as another building or solid terrain. Moves leave terrain, wires, pipes and support behind. Check footprints, especially when the installed build lacks size metadata.
- **Rooms** measures the minimum continuous bottom neutronium thickness on the active asteroid. Four interior cells and a floor give a five-cell pitch. Adjust the reference, offset, widths, shaft clearance and doors or use a selected building. PgUp and PgDn snap to levels with guides enabled. The Pod and a selected Ration Box can be centered one level apart. Guides do not excavate or build.
- **Item Spawner and Resources** distinguish SimHashes from prefab IDs. Food, Ingredients and Medical Supplies are overlapping views. ONI-prefixed filters use game resource categories. Recipe choices share a slot. Changing food identity retains units, temperature, germs and instance ID, so calories can change. Check freshness and prefab-specific behavior after loading.
- **Duplicants** includes traits, interests, attributes, skills, effects, immunity, diet and bionic controls. Cross-model skills and the recovering-breath tag are experiments. The game can remove tags or reject incompatible traits and equipment. Immunity to a named effect does not confer general invulnerability.
- **Geysers and vents** can arrange live and queued vents into a row in a separate colony copy. Optional bays alter terrain and backwalls. Inspect foundations, buried objects, existing bases and release pressure. This retains the source world's generation data and events.
- **Blueprints** are editable experimental layouts. Electrical loads, port alignment, priming, heat transfer and automation need in-game testing. The two-stage heat tap assumes an external heat source and load.
- **Schedules** filters by shift or assigned duplicant. Pick an activity and paint hours across a shift. Each row covers one cycle, so multi-cycle schedules show several rows.
- **Colony and world** has a section picker for teleporters, asteroids, difficulty and terrain tools. **Geysers and vents** filters by state or active asteroid. The whole-colony action applies to all geysers regardless of the visible filters.
- **Save history** compares snapshots and can review edits before saving. **Game catalog** shows installed definitions. **Raw inspector** exposes saved components and templates. Map undo applies only to map edits. Keep a separate copy for other changes.

### Shifts, alarms and priorities

New shifts in Oni Studio start muted. Opening an existing save preserves its settings. Check **Alarm** beside a shift to hear its sound. **Mute all** and **Enable all** include hidden shifts. Both leave the timetable, tones and assignments intact.

Expand **Shift and priority tools** to preview the first shift. **Rebuild shifts** replaces daily schedules and reassigns the crew. Pick 1–24 staggered shifts and a pattern. **Sleep first** gives 20 work blocks, two bedtime blocks and two downtime blocks. The first shift sleeps at 23 and 00, then takes downtime at 01 and 02. **Standard** and **Marathon** put downtime before bed.

ONI allows work during downtime. Eating or relaxing can interrupt ordinary work when eligible. Bedtime permits sleep, which can interrupt digging or building. A duplicant may sleep on the floor if a bed is unavailable, or keep sleeping into downtime while recovering stamina. The order affects what the game can select. It cannot guarantee a full break.

**Duplicants → Priorities** shows the attribute linked to each chore, a heart for a matching interest and any trait restriction. Hover for the installed IDs. **Apply automatic work priorities** uses the editor's ranking of trained levels and interests. It skips disabled and trait-blocked work. The explicit **All work** buttons include disabled work. Both leave groups outside ONI's personal work panel alone. Changing a saved Recreation priority does not add break time.

### Duplicant skills

The Skills tab reads the installed tree for the selected duplicant's model and the save's DLC. Hover over a skill for its ID, tier, prerequisites and known granting traits. Set aptitude on a branch independently from its skills. Zero clears the interest. A pink heart appears when aptitude is positive and the skill has no grant.

| State | Saved mastery | Saved grant | Points spent | Skill morale |
| --- | --- | --- | --- | --- |
| Unlearned | No | No | 0 | None |
| Learned | Yes | No | 1 | Requires tier + 1 using the zero-based game tier. Adds group aptitude truncated toward zero. |
| Granted | Yes | Yes | 0 | No cost or bonus |

The totals cover compatible skills. ONI adds the interest modifier only when its total is positive. Rooms, food, traits and other sources affect the live values separately. **Learn all** can put the duplicant over budget because the editor preserves XP. **Grant all** converts learned skills to grants. The Super preset starts with grants and raises aptitudes to the chosen minimum. Select **Keep skills** to preserve existing mastery and grants.

For an older Super save, use **Grant Valid Skills** on the roster to fill missing compatible grants. Review excluded IDs in the experimental section. Removing known incompatible skills leaves unrecognized mod IDs alone. The command `dotnet run --project src/OniSave.Probe -- --grant-compatible input.sav new-copy.sav` applies both operations, checks a second application and reload, and creates a new file. Append individual unrecognized IDs only when you intend to remove them.

### Quantities and equipment

In **Item spawner**, select a category and optionally a subgroup. Enter the amount **per object** and the number of **objects** separately. Check the total and destination in the bottom bar before spawning. **Find stacks** opens the exact prefab in inventory. Use `=FieldRation` for an exact ID or remove the equals sign for a partial search. Select one prefab in inventory and choose **Spawn more** to return to the spawner.

**Objects** sets the number of records to create. **Per object** sets the amount on each record. An item stores `PrimaryElement.Units`. Its prefab supplies kilograms per unit and, for food, kcal per unit. Select a measurement in the spawner or edit selected rows in Resources. The editor offers conversions when the installed definitions provide the factors.

Power banks have a charge per object. The Atomic Power Bank resets its mass when the game deserializes it. The spawner shows both the raw edit and the expected mass after loading. The quantity buttons affect object count independently of the per-object value.

**Gear & pockets** distinguishes carried, assigned and worn equipment. **Fill O₂** tops up the installed tank capacity after accounting for existing breathable gas. It leaves jet fuel, battery charge and durability alone. Appearance choices in **Super** change the wardrobe independently of physical gear.

## Development

The [public roadmap](https://github.com/SaltyPatron/OniStudio/issues/1) groups work across all three tools. See the [inventory guide](docs/inventory.md) for comparing installed game code, runtime registrations and MCP tools. The [release guide](docs/releasing.md) covers building, verifying and packaging each product.

Install the .NET 10 SDK on Windows. Build from the repository root.

```powershell
dotnet build OniStudio.slnx -c Release -warnaserror
dotnet test tests/OniSave.Tests -c Release --no-build
dotnet run --project src/OniStudio
dotnet run --project src/OniSave.Probe -c Release -- --verify-local
dotnet publish src/OniStudio/OniStudio.csproj -c Release /p:PublishProfile=win-x64-singlefile
```

Integration checks use the installed game and local saves when available. A clean CI runner skips those checks. The static site in `web/` describes the downloadable desktop app. To publish the site, select GitHub Actions as the Pages source and manually run the site workflow. It uploads only the web directory. The editor does not run in a web browser.

For release packaging and independent editor, mod and server checks, see [Releasing](docs/releasing.md).

The optional `--verify-local` probe reserializes discovered local colonies in memory after binding storage. It reports byte mismatches, errors and offline files separately. It never publishes a save.

On Windows, run `pwsh -NoProfile -STA -File tests/Test-OniWorkbench.ps1 -Path <local.sav>` after the Release build. Use a colony with a duplicant, a Printing Pod, a Ration Box and a continuous bottom neutronium boundary on the starting asteroid. The walkthrough assumes the installed catalog includes the Cobalt outfit, Mush Bar, Nutrient Bar and the three supply categories. It exercises WPF controls and reopens edits in memory. Add `-Screenshots artifacts/workbench` to render both layouts locally. These images can contain colony data and game assets. Exclude them from distribution.

## Optional live control

Use a spare colony and a trusted client. The [live play guide](docs/live-play.md) shows how to watch a reservoir during excavation, trace a missing meal and inspect power, pipes and temperature. It also explains how to separate an accepted order from its result and measure a supervised run.

See the [two supervised colonies](https://github.com/SaltyPatron/OniStudio/issues/10) for results and limitations, [Live and MCP](src/OniStudio.LiveMod/README.md) for setup and commands, and [resource checks](docs/inventory.md#check-a-resource-reading) for verification. The [local replay player](web/player.html) reads a capture directory on your device.

## License

MIT. See [LICENSE](LICENSE). Oxygen Not Included is a trademark of Klei Entertainment Inc. This is an independent community project.
