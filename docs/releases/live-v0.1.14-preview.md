# Oni Studio Live 0.1.14 preview

The Windows companion pairs Oni Studio Live 0.1.14 with MCP 0.1.14-preview. Build all three archives with `pwsh -File src/OniStudio.LiveMod/package.ps1` on a machine with ONI and the .NET 10 SDK.

| File | Contents |
| --- | --- |
| `OniStudioLiveTools-v0.1.14-preview.zip` | Game mod, installer, MCP server, PowerShell tools and replay player |
| `OniStudioLive-v0.1.14-preview.zip` | Game mod only |
| `OniStudioMcp-v0.1.14-preview.zip` | Local server, scripts, guide and player |

Verify the ZIP against `OniStudioLive-v0.1.14-preview-SHA256SUMS.txt`. Extract the combined bundle and run `pwsh -File ./install.ps1`. Enable the mod in ONI, restart and press Ctrl+F8 to connect. The server needs the .NET 10 runtime. Use a separate `McpTool/OniStudio.Mcp.exe --live --profile play` process for each client. Check `session_status.compatible` before play. An older mod without a matching capability manifest needs a restart with the matching build.

## Changes

- Compact terrain and fluid maps, filtered lists and inventories, behavior sections, shorter skill readings and watch replies with colony status.
- Rectangular dig, mop and sweep orders. Straight construction runs can join utility segments. Inspect IDs with `order_targets` and group individual orders with `batch_orders`. Successful orders remain if another target fails.
- Crew rerolls return the updated selection. Colony status includes duplicant positions and current alerts.
- The server checks the connected handler before sending orders. Choose `play`, `debug` or `sandbox` at startup. Bare `--live` preserves the full set. Profiles do not isolate the game state of different clients.

See the [live guide](https://github.com/SaltyPatron/OniStudio/blob/live-v0.1.14-preview/src/OniStudio.LiveMod/README.md#compact-reads-and-orders) for examples, field definitions and limits. The public package excludes the development assembly loader.
