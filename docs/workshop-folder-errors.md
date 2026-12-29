# When an ONI Workshop update reports insufficient disk space

Check the first file error in `Player.log` before freeing disk space or reinstalling mods. On Windows the log lives under `%USERPROFILE%\AppData\LocalLow\Klei\Oxygen Not Included`. The previous session may still be in `Player-prev.log`.

## Recognize this failure

Look for a pending reinstall, a denied path under `mods\Steam\<Workshop ID>`, then a failed directory deletion. An empty directory can remain even if Steam has the entire download. Check free space on the drive containing Documents as well. A space warning by itself cannot distinguish these cases.

ONI build 766861 disables a Workshop mod before replacing its directory. The removal step can delete the files first and fail on a read-only directory. When that happens ONI skips the new copy and can leave the mod disabled with `CannotInstall` in `mods.json`. The generic file helper maps both an access exception and an I/O exception to `IOError`. The error dialog shows a space warning for that code. This path also submits a file I/O report, so a submitted report alone does not prove that the process crashed.

## Use Oni Studio

Open **Workshop mods** in the sidebar before launching ONI. Studio checks again when its main window regains focus. The badge counts mods needing attention, including installations it cannot verify. The check runs only while the editor is open. It does not intercept Steam or start a background service.

The common trigger is an updated Workshop version. ONI also schedules replacement on changes to the available mod content and can retry after an earlier failure or load error. For enabled mods, the removal can occur at the next restart. A folder may work for weeks before ONI tries to remove it.

1. **At risk** means a folder is marked read-only. Closing ONI and clearing this attribute before its next restart can prevent a failed update.
2. **Restore** means Studio found missing files or a failed install with a matching local archive. It checks the Steam item, update time, handle and archive size. It verifies copied bytes and preserves existing files. Steam packages with a different timestamp are left for ONI to update.
3. **Review** means Studio cannot verify an installation or the mod has a crash history. Read the reason before proceeding. A folder attribute repair may still be available. Studio does not reset crash counts.
4. **Ready** means the expected paths exist without a read-only directory warning. It does not establish compatibility or detect every form of corruption.

Close ONI and **Scan again** before applying changes. Select individual items or all available repairs. Confirm the totals. The editor keeps a copy of the mod list and a record of the paths it changed under `%LocalAppData%\OniStudio\Workshop\Backups`. A failed batch attempts to remove newly created files and restore original directory flags. Check the message if a rollback is incomplete.

Studio stores the last healthy DLC selections locally in `%LocalAppData%\OniStudio\Workshop\enabled.json`. Restoring these is optional for failed installs with an empty selection. If there is no recorded selection, enable the appropriate mods in ONI. Recheck after a sync. Other programs can mark folders read-only again.

## Check your folders with PowerShell

From a checkout with [Test-OniWorkshopFolders.ps1](../tests/Test-OniWorkshopFolders.ps1), run PowerShell 7.2 or later.

```powershell
$log = Join-Path $env:USERPROFILE 'AppData/LocalLow/Klei/Oxygen Not Included/Player.log'
$rows = ./tests/Test-OniWorkshopFolders.ps1 -PlayerLog $log
$rows | Where-Object { $_.ReadOnly -or $_.DeniedInLog -or $_.SkippedLinks } | Format-Table
```

The check reads directory metadata and the specified log. It does not contact ONI or change file attributes. Omit `-PlayerLog` for a folder scan alone. For a custom location pass `-WorkshopRoot` pointing to ONI’s `mods\Steam` directory. The Steam client’s `steamapps\workshop` download cache is a different directory.

- **ReadOnly** counts currently marked directories, including the mod root. A marked folder is a risk on replacement, even when the mod still works.
- **DeniedInLog** counts matching English access-denied lines, including retries. A historical log can show failures for a mod that has since been restored.
- **SkippedLinks** counts links the scan did not follow. Inspect their actual destinations separately. A zero count of read-only folders cannot exclude sharing conflicts, security software, permissions or a full disk.

## Recover a failed update

Close ONI and back up your mod settings and any custom files. Check the exact Workshop ID and folder in the error. If a directory is read-only, the narrow workaround is to clear the read-only attribute on the affected mod directories, including any marked child directories. Leave unrelated files, permissions and sync settings alone. Retry the update, verify the mod loads and check that it is enabled for the DLC you play. A mod whose files were already removed needs to be installed again. If the attribute returns, check the Documents location and sync behavior.

Klei [documents OneDrive interference with game folders](https://support.klei.com/hc/en-us/articles/360053460711-Oxygen-Not-Included-DLCs-Troubleshooting-Guide). [Players have reported similar update warnings](https://steamcommunity.com/workshop/filedetails/discussion/2094698134/688617594958168750/). A synchronized path alone cannot identify which process set a folder attribute.

## Reproduce the Windows behavior

[Tests/Test-OniWorkshopDeletion.ps1](../tests/Test-OniWorkshopDeletion.ps1) uses newly created dummy folders under Local Application Data. It exercises recursive deletion with normal, archive-only, read-only child and read-only parent directories. It checks the remaining files and then clears the test attribute on the disposable directory. It never takes a game path.

For updater maintainers, unpack and validate the incoming version in a separate directory first. Keep the existing copy and its enabled state until the replacement succeeds. Preserve the failed operation, path and OS error in the dialog. Show a disk-space warning only for an actual space failure.
