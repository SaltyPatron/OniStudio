# Oni Studio

A modern, high-speed **.NET 10 / WPF** save editor for **Oxygen Not Included** built as a native replacement for legacy save editors, with full support for **Base Game, Spaced Out!, Frosty Planet Pack, The Bionic Booster Pack, and Prehistoric Planet Pack**.

## Zero-Copy Asset Architecture
Oni Studio ships **zero copyrighted Klei game assets or hardcoded game tables**. On first launch, it scans your local Oxygen Not Included installation (`Assembly-CSharp.dll`, `sharedassets0.assets`, `elements/*.yaml`, and `strings_template.pot`) and caches the index locally under `%LocalAppData%\OniStudio\install`. When Klei releases new updates or DLCs, Oni Studio automatically picks up new skills, personalities, clothing blueprints, elements, and geyser physics.

## Key Features
- **HD Map & Terrain Editor:** Seamless 128×128 ONI terrain textures, 6 overlays (Terrain, Temperature, Mass, Germs, Radiation, Backwall), 7 tools (Pick, Paint, Flood Fill, Box, Copy, Stamp, Replace), Eyedropper, 25-step undo/redo, and interactive **Pick on Map** coordinate targeting.
- **Duplicants (Organic & Bionic):**
  - Live **KAnim Portrait Preview** rendered directly from local game assets (`head_swap`, `hair_swap`, `hat_swap`).
  - Full **Appearance Mix & Match** (`Accessorizer`: hair, head, eyes, mouth, body, skin) + **394+ Duplicant Outfit Blueprints** (`WearableAccessorizer`: top, bottom, gloves, shoes) harvested live from `BlueprintProvider`.
  - **Model & DLC-safe Skill Mastery** (automatically isolates Organic `Minion` vs. `BionicMinion` skills to prevent `SkillAttributePerk` `OnSpawn()` crashes).
  - **Bionic Boosters (`BionicUpgradesMonitor`)**, Vitals (Calories, Oil, Gunk, Oxygen Tank, Internal Battery), Attributes, Traits, Interests, Chore Priorities, and Pocket Inventory.
- **Phase-Stable Item & Material Spawner:**
  - Search & filter across 750+ solids, liquids, gases, foods, suits, critters, eggs, seeds, and artifacts.
  - **Auto Stable Temperature** engine derived from ONI's `elements/*.yaml` bounds (`lowTemp` / `highTemp`) keeps every spawned material as close to 21 °C as possible without flashing to gas or freezing solid, with live stability warnings and one-click **Snap to Safe Temp**.
  - Spawn to the Printing Pod, a Duplicant's feet/pockets, Storage Containers, or custom map coordinates, plus **Batch Spawn Basket** and **Quick Kits**.
- **Resources, Buildings, Pipes & Critters:**
  - Colony-wide material audit across **Loose Debris, Storage, and World Tiles**, debris consolidation (FPS boost), and loose debris deletion.
  - Bulk **Building Material Swap**, **Repair All Damaged**, **Cool to 20 °C**, **Enable/Disable**, and **Empty Liquid / Gas Conduits**.
  - **Critters & Eggs** manager (Wild/Tame filter, Tame & Feed, Reset Age, Incubate Eggs to 99%, Cull Wild Critters).
- **Interactive Schedules:** Click-and-drag 24-hour block painting (Work / Bathtime / Downtime / Bedtime), shift staggerer (8/12/24/Marathon), inline renaming, and Duplicant shift assignment.
- **Geysers & Vents:** Live eruption/dormancy physics calculator (`g/s`, `kg/cycle`, active/dormant cycles, overpressure) derived directly from `GeyserGenericConfig`, uncover/max controls, and geyser spawner.
- **Asteroids & Spaced Out! Cluster:** Inspect all asteroids (world/story traits, counts), rename/discover hidden asteroids, jump directly to any asteroid map, and inspect active rockets.
- **Save Safety & Visual Diff:** Automatic timestamped backups before overwriting saves, unsaved-changes guard, colony lineage browser, and live **Preview Unsaved Edits vs. Disk** diff.

## Building & Publishing

Requires **.NET 10 SDK** on Windows (`net10.0-windows`):

```powershell
# Build & run
dotnet build src\OniStudio\OniStudio.csproj -c Release
dotnet test tests\OniSave.Tests\OniSave.Tests.csproj -c Release

# Publish self-contained single-file executable (no .NET runtime required for end users)
dotnet publish src\OniStudio\OniStudio.csproj /p:PublishProfile=win-x64-singlefile
```

## License
MIT — see [LICENSE](LICENSE). Oxygen Not Included is a trademark of Klei Entertainment Inc.
