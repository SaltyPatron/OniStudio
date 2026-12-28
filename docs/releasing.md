# Release the editor, Live and MCP

Build from the same clean revision on Windows. Record the full commit, .NET SDK, installed ONI build, DLC and mod set used for gameplay checks. Keep the editor version, MCP version and Live version independent. The combined bundle uses Live's version. Include the actual bundled MCP version in the release notes.

## Build and check

Run in PowerShell 7.2 or later from the repository root. The editor and server use the .NET 10 SDK. The mod also needs an installed game. Set `ONI_INSTALL` to its root if necessary.

```powershell
git rev-parse HEAD
git status --short
dotnet build OniStudio.slnx -c Release -warnaserror
dotnet test tests/OniSave.Tests -c Release --no-build
dotnet publish src/OniStudio/OniStudio.csproj -p:PublishProfile=win-x64-singlefile
& ./src/OniStudio.LiveMod/package.ps1
```

Each command must succeed. Check for skipped installation and colony tests. To build just the server, use `& ./src/OniStudio.Mcp/package.ps1`. The Live script produces separate mod, server and bundle ZIPs and a SHA-256 file. The bundle contains the same server files plus the mod and installer. Keep the `DevMod` directory out of releases.

For a local portable editor preview, package the single executable and its two documents. Use the versions in the checkout to identify the exact files.

```powershell
$editorVersion = ([xml](Get-Content src/OniStudio/OniStudio.csproj -Raw)).Project.PropertyGroup.Version
$serverVersion = ([xml](Get-Content src/OniStudio.Mcp/OniStudio.Mcp.csproj -Raw)).Project.PropertyGroup.Version
$modVersion = ((Select-String -Path src/OniStudio.LiveMod/mod_info.yaml -Pattern '^version: (.+)$').Matches[0].Groups[1].Value)
$exe = 'src/OniStudio/bin/Release/net10.0-windows/publish/win-x64-singlefile/OniStudio.exe'
$editor = "artifacts/OniStudio-v$editorVersion-win-x64-portable.zip"
$server = "artifacts/OniStudioMcp-v$serverVersion.zip"
$mod = "artifacts/OniStudioLive-v$modVersion-preview.zip"
$bundle = "artifacts/OniStudioLiveTools-v$modVersion-preview.zip"
Compress-Archive -LiteralPath $exe,'LICENSE','README.md' -DestinationPath $editor
& ./tests/Test-OniPackages.ps1 -Server $server -Editor $editor -Mod $mod -Bundle $bundle
Get-FileHash -LiteralPath $exe,$editor,$server,$mod,$bundle -Algorithm SHA256 | ForEach-Object {
    "$($_.Hash.ToLowerInvariant())  $(Split-Path -Leaf $_.Path)"
} | Set-Content -Encoding utf8 artifacts/preview-SHA256SUMS.txt
```

The ZIP checks reject missing, duplicate, empty and unexpected entries. They inspect the mod metadata for the development loader and compare every shared file in the combined bundle to the standalone archives.

## Exercise the actual downloads

For a local filesystem check, run `& ./tests/Test-OniUpgrade.ps1 -PreviousMod $previous -Bundle $bundle` with a previous standalone mod ZIP and the new trusted local bundle. This uses a new temporary mods directory under `artifacts` and runs the bundled installer. Check the game lifecycle separately.

1. Extract into empty directories. Start the portable editor without Live or MCP. Open a copy, save unchanged, compare it and reload in ONI. Exercise a targeted change separately.
2. Start the standalone server without the mod. Check `tools/list`, an installed item, a read-only save snapshot and the disconnected response. Confirm the editor can remain closed.
3. Install the extracted mod in a clean local mods directory. Follow ONI's restart prompt. Check manual Ctrl+F8 connection at the menu, loading, disconnect, remembered auto-connect across a restart, and turning auto-connect off. Repeat using the bundle installer.
4. With a paused colony, run the [inventory and diagnostic checks](inventory.md#investigate-a-job) against the extracted server using `-Server`. Check the live host and handler IDs against the packaged DLL. A hot update tests the action code separately from a cold launch.
5. Install an update over the previous version. Record the backup folder printed by `install.ps1`. Repeat installation to check the unchanged path. To roll back, close ONI and run the installer with `-Source` pointing at that backup. Compare all three files with the original and reconnect after launch.

## Publish a matching release

The release workflow builds the Windows editor and server on tag push or manual dispatch. Check that the tag resolves to the reviewed commit and matches the editor version. A prerelease suffix marks the release as a preview. CI does not have the ONI installation needed to build Live.

Build the mod and bundle locally from that tag. Compare the server ZIP's **entry hashes** with the copy inside the bundle using `Test-OniPackages.ps1` and the downloaded CI server. ZIP timestamps can change an archive hash. Resolve any file differences before uploading. In GitHub Releases, edit the matching release and attach the standalone mod and bundle. Publish checksums for the actual uploaded bytes. Keep CI's server digest if uploading only the two additional files. Download every asset and check the hashes again.

Run the separate Pages workflow only after the target documentation is on the default branch. Verify each public link while signed out, including the latest stable release, preview downloads, source guides and replay player. Keep unpublished features clearly labeled. Track outstanding qualifications in [issue #2](https://github.com/SaltyPatron/OniStudio/issues/2).
