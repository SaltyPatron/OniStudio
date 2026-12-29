# Oni Studio MCP

This local Windows stdio server lets a client inspect installed ONI data, read a save snapshot and operate a running colony. It needs the .NET 10 runtime. The client provides the AI model. The server has no listening network port.

Build just the server package with `pwsh -File src/OniStudio.Mcp/package.ps1` from the repository root using the .NET 10 SDK. This build works without ONI installed. Extract the resulting `artifacts/OniStudioMcp-v*.zip` on the machine with ONI.

| Launch arguments | Tools exposed |
| --- | --- |
| None | Installed categories, prefabs, elements and recipes |
| `--save "C:\Saves\Colony.sav"` | Catalog plus a read-only snapshot of one local file taken at startup |
| `--live --profile play` | Colony setup, normal orders, compact reads and independent watches |
| `--live --profile debug` | Adds inspection, recording and troubleshooting controls without direct stat edits, cues or ultra speed |
| `--live --profile sandbox` or `--live` | Complete catalog, including cheats and cue playback |

You can combine the snapshot and live options. The snapshot stays fixed while the game advances. Use a trusted MCP client. Its model provider may receive returned data.

For gameplay, install [Oni Studio Live](../OniStudio.LiveMod/README.md) separately or extract the combined **OniStudioLiveTools** package. Enable the mod, restart when ONI asks, and press Ctrl+F8 at the menu. Configure your host to launch the executable directly.

```json
{
  "mcpServers": {
    "oni-studio": {
      "command": "C:\\Tools\\OniStudioMcp\\McpTool\\OniStudio.Mcp.exe",
      "args": ["--live", "--profile", "play"]
    }
  }
}
```

The server can start before ONI. Check `session_status` for the profile, expected version, connected version, handler ID and compatibility. While disconnected, `tools/list` describes the selected profile. After connection the server intersects it with the active handler's commands. Missing or mismatched manifests leave status, connection waits and offline tools available. Install the matching pair and restart the host and game. Persistent clients receive `notifications/tools/list_changed` on session or handler changes unless launched with `--no-watch`. Refresh discovery in clients that cache schemas.

Give each host its own stdio process. They share the game's session, clock, orders and menu selection. The bridge takes one request per Unity frame. Closing one client leaves the others connected. Use distinct owner labels with `watch_create` and keep the returned ID for `wait_for_watch_id`. Coordinate pause and resume between clients. Profiles restrict discovery and calls within one process. Any local client with access to the game folder can launch another server.

For small replies, see [maps, filters and orders](../OniStudio.LiveMod/README.md#compact-reads-and-orders). The [live tools guide](../OniStudio.LiveMod/README.md#control-model-usage) covers thresholds, gameplay, recording and measuring token usage.

With `--save path.sav`, take an instance ID from `save_colony` and pass it to `save_dupe` as `dupe`. Choose one `section` per request.

| Section | Saved data |
| --- | --- |
| `skills` | Traits, compatible skill totals, missing prerequisites, matching trait definitions, grant IDs, XP, aptitudes and saved chore priorities |
| `attributes` | Trained levels and XP, health flag, amounts, sicknesses, effects and immunities |
| `machines` | Saved state machines, parsed field names and bionic booster slots |
| `templates` | Actual component schemas, member types, saved summaries and opaque or custom tail sizes |

Use the live guide to [track food and growth](../OniStudio.LiveMod/README.md#track-food-and-growth), [inspect utilities and heat](../OniStudio.LiveMod/README.md#inspect-utilities-and-heat) and [issue player orders](../OniStudio.LiveMod/README.md#issue-player-orders). The server and the game action handler must both support the requested tools.

For per-stack logistics, [move a specific stack](../OniStudio.LiveMod/README.md#move-a-specific-stack) and [follow a meal](../OniStudio.LiveMod/README.md#follow-one-meal) from selection to consumption. Food permissions apply by type. A sensor can point at a different food during an active meal. Use the observed portion and calories to identify what was eaten.

For [a reservoir watch, a food investigation and usage measurements](../../docs/live-play.md), start with a paused test colony. Compare the server's `tools/list` with a real read from the connected handler. If development code changes, refresh the client's tool list after rebuilding the server, then recheck the game session and any watches or meal observers. The [resource checks](../../docs/inventory.md#check-a-resource-reading) can target an extracted server with `-Server`.

For live comparisons use `skill_tree`, `attribute_sources`, `booster_slots` and `behavior`. Read-only waits can share a connection with other requests. Match out-of-order replies by ID. See [independent watches](../OniStudio.LiveMod/README.md#wait-for-a-change) for cancellation and lifetime.

Use `schedules` for live timetables, interrupt priorities and alarm flags. Pass selected index and name pairs to [`set_schedule_alarms`](../OniStudio.LiveMod/README.md#inspect-shifts-and-change-alarm-sounds) to change just the sound settings.
