# Oni Studio

Three Windows tools for Oxygen Not Included share this repository. Each reads data from your installation or the running game. Keep game files, caches, saves, recordings and generated sprites out of release packages.

| Tool | What it does | What you need |
| --- | --- | --- |
| [Oni Studio](#start-with-a-copy) | Open, edit, compare and save colonies offline | The portable Windows x64 editor and your installed game |
| [Oni Studio Live](src/OniStudio.LiveMod/README.md) | Run hooks, issue game orders, monitor conditions and record gameplay inside ONI | The local mod enabled in ONI and a local client to issue commands |
| [Oni Studio MCP](src/OniStudio.Mcp/README.md) | Give an AI client access to the catalog, a save snapshot or the running game over stdio | .NET 10 and an MCP host. Live play also requires the connected mod |

For live AI play, the **OniStudioLiveTools** bundle contains the mod and the server. Start ONI, enable the mod and follow ONI's restart prompt. Press Ctrl+F8 at the main menu or in a colony to connect. Configure your client to launch `McpTool/OniStudio.Mcp.exe --live`. The editor can stay closed.

## Start with a copy

Download the portable ZIP from [GitHub Releases](https://github.com/SaltyPatron/OniStudio/releases/latest), extract it and run `OniStudio.exe`. A SHA-256 checksum verifies file contents. The current source may include features ahead of the latest release. Set `ONI_INSTALL` to a trusted local game folder if discovery misses your installation.

1. Open a spare colony using Ctrl+O. Keep an independent original, especially when using cloud sync.
2. Use Ctrl+K to find a workspace, prefab, building or duplicant. Ctrl+Shift+D compares current edits with disk. The summary covers recognized fields. It cannot explain every raw component change.
3. Ctrl+S creates a numbered `.edited.sav` when starting from a regular save. An already edited file can be replaced. Ctrl+N writes a separate file copy. Enable automatic backups in Settings for replacements.
4. Load the copy in ONI with the same mods and DLC. Check the colony, advance the simulation and save again before using it as your primary colony.

The writer stages and reopens each file, comparing the header and uncompressed body. An unchanged body reuses the original compressed stream. Skill cleanup and map reveal require explicit edits. A readable file can still contain invalid game state.

## Workspaces

- **Map and terrain** supports dragging, Ctrl-click groups, arrows, Shift+arrow for five cells, percentage alignment, precise coordinates and map undo/redo. Moves translate objects. They leave terrain, wires, pipes and support behind. Check footprints, especially when the installed build lacks size metadata.
- **Rooms** measures the minimum continuous bottom neutronium thickness on the active asteroid. Four interior cells and a floor give a five-cell pitch. Adjust the reference, offset, widths, shaft clearance and doors or use a selected building. PgUp and PgDn snap to levels with guides enabled. The Pod and a selected Ration Box can be centered one level apart. Guides do not excavate or build.
- **Item Spawner and Resources** distinguish SimHashes from prefab IDs. Food, Ingredients and Medical Supplies are overlapping views. ONI-prefixed filters use game resource categories. Recipe choices share a slot. Changing food identity retains units, temperature, germs and instance ID, so calories can change. Check freshness and prefab-specific behavior after loading.
- **Duplicants** includes traits, interests, attributes, skills, effects, immunity, diet and bionic controls. Cross-model skills and the recovering-breath tag are experiments. The game can remove tags or reject incompatible traits and equipment. Immunity to a named effect does not confer general invulnerability.
- **Geysers and vents** can arrange live and queued vents into a row in a separate colony copy. Optional bays alter terrain and backwalls. Inspect foundations, buried objects, existing bases and release pressure. This retains the source world's generation data and events.
- **Blueprints** are editable experimental layouts. Electrical loads, port alignment, priming, heat transfer and automation need in-game testing. The two-stage heat tap assumes an external heat source and load.
- **History, schedules, colony settings, raw inspector and catalog** remain available from the sidebar.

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

The optional `--verify-local` probe reserializes discovered local colonies in memory after binding storage. It reports byte mismatches, errors and offline files separately. It never publishes a save.

## Optional live control

[Oni Studio Live and MCP](src/OniStudio.LiveMod/README.md) build separately. The normal editor needs neither. The [local replay player](web/player.html) reads a capture directory on your device.

## License

MIT. See [LICENSE](LICENSE). Oxygen Not Included is a trademark of Klei Entertainment Inc. This is an independent community project.
