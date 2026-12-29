# Release the editor, Live and MCP

Build from the same clean revision on Windows. Record the full commit, .NET SDK, installed ONI build, DLC and mod set used for gameplay checks. Version the editor independently. The combined bundle requires matching Live and MCP major, minor and patch versions. Include the actual bundled MCP version in the release notes.

## Build and check

Run in PowerShell 7.2 or later from the repository root. The editor and server use the .NET 10 SDK. The mod also needs an installed game. Set `ONI_INSTALL` to its root if necessary.

```powershell
git rev-parse HEAD
git status --short
dotnet build OniStudio.slnx -c Release -warnaserror
dotnet test tests/OniSave.Tests -c Release --no-build
$editor = & ./src/OniStudio/package.ps1
& ./tests/Test-OniPackages.ps1 -Editor $editor.Zip -EditorChecksums $editor.Checksums
```

Check for skipped installation and colony tests. The editor script reads the project version, requires matching notes in `docs/releases`, verifies the executable version and writes the ZIP and `SHA256SUMS.txt` under `artifacts/editor/<tag>/`. An explicit `-Tag` must match the project. Only the editor ZIP and the two-entry checksum file belong in its release. The checksum file includes the executable inside the ZIP.

### Build the optional companions separately

The MCP build works without ONI. Use `& ./src/OniStudio.Mcp/package.ps1` for just the server. On a machine with ONI, build all three companion ZIPs together and verify their shared files. Keep the development loader out of releases.

```powershell
& ./src/OniStudio.LiveMod/package.ps1
```

The script writes three SHA-256 entries and runs `tests/Test-OniPackages.ps1` on the standalone server, mod and combined bundle. It rejects missing, duplicate, empty or unexpected entries, checks the mod for the development loader and compares shared files byte for byte. Read the filenames from `artifacts/OniStudioLive-v*-preview-SHA256SUMS.txt` for this build.

## Run on a Windows host

For an on-demand check outside GitHub Actions, review the source and run the following in a clean checkout on Windows with PowerShell 7.4 or newer. Pass one or more local test colonies to exercise the editor.

```powershell
$commit = git rev-parse HEAD
& ./tests/Invoke-OniWindowsCheck.ps1 -Commit $commit -WorkbenchSave $firstColony,$secondColony
```

The script checks out that exact local commit in a fresh directory under `artifacts`, runs the tests, checks both packages and runs the requested WPF walkthroughs. The result includes the checkout and ZIP paths. The test report and colony data stay local. Check the skip count when the game or a suitable save is unavailable.

After pushing the reviewed commit, add `-ReportToGitHub` to send a separate `oni-studio/windows-local` commit status through the authenticated GitHub CLI. It reports the test and walkthrough counts and package result. The GitHub Actions result remains independent. Do not run unreviewed contributor code on a machine with personal files or credentials.

## Install the Windows Actions service

Use a dedicated Windows x64 build machine with Git, PowerShell 7.4+ and GitHub CLI on the machine PATH. Authenticate `gh` as an administrator of `SaltyPatron/OniStudio`. From the repository root in elevated PowerShell, run

```powershell
pwsh -NoProfile -File .\deploy\Install-OniRunner.ps1
```

Add `-CheckOnly` for a read-only preflight without elevation. The installer checks the official runner ZIP against GitHub’s SHA-256, sets the repository to require maintainer approval for all external fork workflows, then registers a persistent service under `C:\Program Files\OniStudioRunner`. It uses Network Service, starts at boot and checks that GitHub sees all four labels (`self-hosted`, `Windows`, `X64`, `oni-studio`). Repeating the command checks the matching installation and starts the service if stopped. It refuses to replace a different registration.

Main pushes, manual **CI** runs on main with `self_hosted` selected, and editor draft builds on main or version tags use the service. The workflows install .NET 10 in its tool cache. Other branches and pull requests use GitHub-hosted Windows workers. Check the test summary for skipped cases when the service lacks access to game files or colonies. The service does not run the interactive editor walkthrough.

This is a public repository. A contributor can propose workflow changes that target a different runner. Review all workflow changes before approving fork runs. Keep personal data and credentials off the build machine. See [GitHub’s guidance on self-hosted runners](https://docs.github.com/en/actions/reference/security/secure-use#hardening-for-self-hosted-runners).

## Exercise the actual downloads

For a local filesystem check, run `& ./tests/Test-OniUpgrade.ps1 -PreviousMod $previous -Bundle $bundle` with a previous standalone mod ZIP and the new trusted local bundle. This uses a new temporary mods directory under `artifacts` and runs the bundled installer. Check the game lifecycle separately.

1. Extract into empty directories. Start the portable editor without Live or MCP. Open a copy, save unchanged, compare it and reload in ONI. Exercise a targeted change separately.
2. Start the standalone server without the mod. Check `tools/list`, an installed item, a read-only save snapshot and the disconnected response. Confirm the editor can remain closed.
3. Install the extracted mod in a clean local mods directory. Follow ONI's restart prompt. Check manual Ctrl+F8 connection at the menu, loading, disconnect, remembered auto-connect across a restart, and turning auto-connect off. Repeat using the bundle installer.
4. With a paused colony, run the [inventory and diagnostic checks](inventory.md#investigate-a-job) and [resource checks](inventory.md#check-a-resource-reading) against the extracted server using `-Server`. Compare the live host and handler module IDs with the packaged DLL. Record cold launch results separately from development handler updates.
5. Install an update over the previous version. Record the backup folder printed by `install.ps1`. Repeat installation to check the unchanged path. To roll back, close ONI and run the installer with `-Source` pointing at that backup. Compare all three files with the original and reconnect after launch.

## Draft and publish

The editor workflow runs on a version tag or manual dispatch. Select the reviewed commit and its exact project version. A tag that already exists must point to that commit. A version suffix marks a prerelease. The workflow creates a draft and leaves existing releases alone. CI checks the editor and MCP archives independently. The release workflow attaches only the editor ZIP and checksum file.

To stage the same draft locally with the GitHub CLI after pushing the reviewed source, run the following from a clean checkout. Use `--prerelease` only for a preview. If the commit changes, rebuild and verify the files against the new source before publication.

```powershell
$editor = & ./src/OniStudio/package.ps1
gh release create $editor.Tag $editor.Zip $editor.Checksums --draft --prerelease --target (git rev-parse HEAD) --title "Oni Studio $($editor.Tag)" --notes-file $editor.Notes
```

Review the draft, its target SHA and both uploaded files. After publication, download both files into a new directory and run `Test-OniPackages.ps1 -Editor <zip> -EditorChecksums <file>` on those bytes. Share the exact tag link in the announcement. GitHub's latest stable link can point to an older release. Track the editor launch in [#14](https://github.com/SaltyPatron/OniStudio/issues/14).

Qualify the optional companion packages independently in [#2](https://github.com/SaltyPatron/OniStudio/issues/2). Include the matching server and mod versions, source revision and digests of the actual downloads. Use the separate Pages workflow once the guides are on the default branch. Verify the public site, source guides, replay player and download links while signed out.

## Stage all products locally

Use PowerShell 7.4 on a Windows desktop with ONI installed and the bridge disconnected. Supply a populated save with an editable shift alarm and a previous standalone mod archive. This runs the exact-commit Windows check and opens a disposable copy in the extracted editor. It does not install anything in the game or publish files.

```powershell
$candidate = & ./tests/New-OniCandidate.ps1 -Save $colony -PreviousMod $previous
$candidate | Format-List
```

The resulting directory has separate editor, companion and website folders. Use the returned edited save to check the changed alarm in ONI. Advance the colony, save again and verify the alarm persists. Run the manual connection and restart checks above with the matching LiveTools bundle. The candidate manifest and test outputs stay local.

The companion release uses the prefix `live-v` to keep it separate from the editor workflow. Use the matching notes under `docs/releases`. Upload the three ZIPs and their checksum file together. Check the downloaded files with `tests/Test-OniPackages.ps1 -Server $server -Mod $mod -Bundle $bundle -LiveChecksums $checksums`. Never attach the development loader. For a pre-existing editor draft, compare its target and asset digests with the candidate before publishing. A changed target needs fresh uploads.

## Prepare a community post

Match the example to the exact download. For an editor post, include a change readers can inspect in the comparison view and check after reloading a copy. Keep the screenshot captions, discussion drafts and usage figures outside the executable archive. Invite reports with the game build, DLC, relevant mods and a minimal reproduction.

For a live demonstration, distinguish the advertised MCP tools, the handler loaded by the game and the actions verified in the colony. Identify operator interventions, development reloads and any gaps in observation. Use the [measurement guide](live-play.md#measure-a-run) to separate gameplay and development time. Link only to public material and keep saves, raw event logs and client transcripts private.
