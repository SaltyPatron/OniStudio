#requires -Version 7.2
# Use trusted local build outputs. Exercise the bundled installer in a new,
# isolated mods directory. Preserve the files under artifacts for inspection.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PreviousMod, [Parameter(Mandatory)][string]$Bundle)
$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path "$PSScriptRoot/../artifacts/upgrade-$([guid]::NewGuid().ToString('N'))").FullName
Expand-Archive -LiteralPath $Bundle -DestinationPath "$root/bundle"
Expand-Archive -LiteralPath $PreviousMod -DestinationPath "$root/previous"
$mods = (New-Item -ItemType Directory -Path "$root/mods").FullName
$installer = "$root/bundle/install.ps1"

function Assert-InstalledFiles([string]$Source) {
    foreach ($name in 'OniStudioLive.dll','mod_info.yaml','mod.yaml') {
        $expected = (Get-FileHash -LiteralPath "$Source/$name").Hash
        if ((Get-FileHash -LiteralPath "$mods/local/OniStudioLive/$name").Hash -cne $expected) {
            throw "Installed $name differs from $Source."
        }
    }
}

$original = $env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA = "$root/data"
    & $installer -ModsRoot $mods -Source "$root/previous/OniStudioLive"
    Assert-InstalledFiles "$root/previous/OniStudioLive"
    & $installer -ModsRoot $mods
    Assert-InstalledFiles "$root/bundle/OniStudioLive"
    & $installer -ModsRoot $mods
    $backups = @(Get-ChildItem -LiteralPath "$root/data/OniStudio/ModBackups" -Directory)
    if ($backups.Count -ne 1) { throw 'Expected exactly one backup after upgrade and unchanged reinstall.' }
    & $installer -ModsRoot $mods -Source $backups[0].FullName
    Assert-InstalledFiles "$root/previous/OniStudioLive"
    "Verified staged install, upgrade, unchanged reinstall and rollback in $root"
} finally { $env:LOCALAPPDATA = $original }
