#requires -Version 7.2
<#
.SYNOPSIS
Inspect Windows ONI Workshop copies without starting the game or changing files.
.DESCRIPTION
One row per Steam ID. ReadOnly counts directories including the mod folder.
DeniedInLog counts matching lines, including retries, in an optional Player.log.
Folder attributes describe the current disk state. A log can be from an earlier run.
Use -PlayerLog with a copy of the relevant log if ONI has already restarted.
#>
[CmdletBinding()]
param(
    [string]$WorkshopRoot = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Klei/OxygenNotIncluded/mods/Steam'),
    [string]$PlayerLog
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This check uses Windows directory attributes.' }
$root = Get-Item -Force -LiteralPath $WorkshopRoot
if (!$root.PSIsContainer -or $root.LinkTarget) { throw 'Provide the actual Workshop directory.' }

# Never echo log lines or local paths. Keep IDs even if the directory has gone.
$denied = @{}
if ($PSBoundParameters.ContainsKey('PlayerLog')) {
    foreach ($line in [IO.File]::ReadLines((Get-Item -LiteralPath $PlayerLog).FullName)) {
        if ($line -match 'Access to the path .*?[\\/]mods[\\/]Steam[\\/](?<id>[0-9]+)(?:[\\/]|[''"]).*?is denied') {
            $denied[$Matches.id]++
        }
    }
}
$folders = @{}
foreach ($folder in $root.EnumerateDirectories()) {
    if ($folder.Name -match '^[0-9]+$') { $folders[$folder.Name] = $folder }
}
$ids = @(@($folders.Keys) + @($denied.Keys) | Sort-Object -Unique)
if (!$ids.Count) { throw 'No Steam mod folders or matching log entries found.' }

foreach ($id in $ids) {
    $pending = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    if ($folders.ContainsKey($id)) { $pending.Push($folders[$id]) }
    $dirs = $files = $readOnly = $skippedLinks = 0
    while ($pending.Count) {
        $dir = $pending.Pop()
        # Cloud placeholders can be reparse points. Skip actual symlinks and junctions.
        if ($dir.LinkTarget) { $skippedLinks++; continue }
        $dirs++
        if ($dir.Attributes -band [IO.FileAttributes]::ReadOnly) { $readOnly++ }
        foreach ($item in $dir.EnumerateFileSystemInfos()) {
            if ($item -is [IO.DirectoryInfo]) { $pending.Push($item) }
            else { $files++ }
        }
    }
    [pscustomobject]@{
        SteamId      = $id
        Present      = $folders.ContainsKey($id)
        Files        = $files
        Directories  = $dirs
        ReadOnly     = $readOnly
        SkippedLinks = $skippedLinks
        DeniedInLog  = if ($PSBoundParameters.ContainsKey('PlayerLog')) { [int]$denied[$id] }
    }
}
