# Oni Studio MCP

This local Windows stdio server lets a client inspect installed ONI data, read a save snapshot and operate a running colony. It needs the .NET 10 runtime. The client provides the AI model. The server has no listening network port.

Build just the server package with `pwsh -File src/OniStudio.Mcp/package.ps1` from the repository root using the .NET 10 SDK. This build works without ONI installed. Extract the resulting `artifacts/OniStudioMcp-v*.zip` on the machine with ONI.

| Launch arguments | Tools exposed |
| --- | --- |
| None | Installed categories, prefabs, elements and recipes |
| `--save "C:\Saves\Colony.sav"` | Catalog plus a read-only snapshot of one local file taken at startup |
| `--live` | Catalog plus control of the connected game, including actions that alter the colony |

You can combine the snapshot and live options. The snapshot stays fixed while the game advances. Use a trusted MCP client. Its model provider may receive returned data.

For gameplay, install [Oni Studio Live](../OniStudio.LiveMod/README.md) separately or extract the combined **OniStudioLiveTools** package. Enable the mod, restart when ONI asks, and press Ctrl+F8 at the menu. Configure your host to launch the executable directly.

```json
{
  "mcpServers": {
    "oni-studio": {
      "command": "C:\\Tools\\OniStudioMcp\\McpTool\\OniStudio.Mcp.exe",
      "args": ["--live"]
    }
  }
}
```

The server can start before the game. Call `session_status` to check the connection. After a colony loads, read `cluster_status`, set a `watch_start` condition and use `wait_for_watch` to let the game run between decisions. The [live tools guide](../OniStudio.LiveMod/README.md#control-model-usage) covers thresholds, gameplay, recording and measuring token usage.

With `--save path.sav`, take an instance ID from `save_colony` and pass it to `save_dupe` as `dupe`. Choose one `section` per request.

| Section | Saved data |
| --- | --- |
| `skills` | Traits, compatible skill totals, missing prerequisites, matching trait definitions, grant IDs, XP, aptitudes and saved chore priorities |
| `attributes` | Trained levels and XP, health flag, amounts, sicknesses, effects and immunities |
| `machines` | Saved state machines, parsed field names and bionic booster slots |
| `templates` | Actual component schemas, member types, saved summaries and opaque or custom tail sizes |

For live comparisons use `skill_tree`, `attribute_sources`, `booster_slots` and `behavior`. Read-only waits can share a connection with other requests. Match out-of-order replies by ID. See [independent watches](../OniStudio.LiveMod/README.md#wait-for-a-change) for cancellation and lifetime.

Use `schedules` for live timetables, interrupt priorities and alarm flags. Pass selected index and name pairs to [`set_schedule_alarms`](../OniStudio.LiveMod/README.md#inspect-shifts-and-change-alarm-sounds) to change just the sound settings.
