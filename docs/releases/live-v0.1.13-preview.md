## Oni Studio Live and MCP for Windows

Use these experimental companions with a local Oxygen Not Included installation. The standalone Windows editor is a separate download. The mod targets ONI build 766861 or later. Updates, DLC and mods can change available actions. Keep a spare colony for tests.

| Download | Contents |
| --- | --- |
| `OniStudioLiveTools-v0.1.13-preview.zip` | Live 0.1.13, MCP 0.1.13-preview, installer, PowerShell client and replay player |
| `OniStudioLive-v0.1.13-preview.zip` | Only the ONI mod folder |
| `OniStudioMcp-v0.1.13-preview.zip` | Server, client scripts, guide and replay player. Requires the .NET 10 runtime. |

Compare the SHA-256 of the ZIP with its entry in `OniStudioLive-v0.1.13-preview-SHA256SUMS.txt`. Install one copy of the mod. The combined bundle includes the standalone files.

### Choose access

- For offline inspection, run the server from a local MCP client without arguments for installed definitions or with `--save` and a save path for a read-only snapshot.
- For live control, extract the combined bundle and run `pwsh -File ./install.ps1` from its folder. Enable Oni Studio Live in ONI and restart when prompted. Press Ctrl+F8 to connect or disconnect. Configure the client to launch `McpTool/OniStudio.Mcp.exe --live`. Try `session_status` first.
- Local programs under your Windows account can access a connected game. Live commands can change colonies, save checkpoints and record the screen. Use trusted clients and check what your model provider receives. The release mod excludes the development code loader.

### What to try

Follow a meal, compare plant requirements with conditions at the tile, inspect a wire or pipe, and pause when liquid reaches a dry cell. Use item IDs for relocation. Verify delivery and consumption independently. Food permissions affect a type, and a missing source ID leaves a meal's original stack unresolved. A sweeper preview only tests geometry.

Keep the previous installation until the new one has loaded. The bundled installer prints the backup location when replacing a mod. To restore, close ONI and run `pwsh -File ./install.ps1 -Source "<backup directory>"` from the bundle folder.

[Report a problem](https://github.com/SaltyPatron/OniStudio/issues/new) with the ONI build, DLC, mods, package names and steps. Please omit private paths, saves and logs.
