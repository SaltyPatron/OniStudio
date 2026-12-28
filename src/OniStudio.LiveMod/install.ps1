[CmdletBinding()]
param(
    [string]$ModsRoot = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Klei/OxygenNotIncluded/mods'),
    [string]$Source
)
$ErrorActionPreference = 'Stop'
if (!$Source) {
    $Source = Join-Path $PSScriptRoot 'OniStudioLive'
    if (!(Test-Path -LiteralPath $Source)) { $Source = Join-Path $PSScriptRoot '../../artifacts/OniStudioLive' }
}
if (!(Test-Path -LiteralPath $ModsRoot -PathType Container)) { throw 'Choose the Klei mods directory using -ModsRoot.' }
$files = 'OniStudioLive.dll','mod.yaml','mod_info.yaml'
$dest = Join-Path $ModsRoot 'local/OniStudioLive'
$backup = $null
$changes = @()
foreach ($name in $files) {
    $src = Join-Path $Source $name
    $path = Join-Path $dest $name
    if (!(Test-Path -LiteralPath $src -PathType Leaf)) { throw "Missing build output $name." }
    if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $src).Hash -ne (Get-FileHash -LiteralPath $path).Hash) {
        $changes += $name
    }
}
if (!$changes.Count) { 'Installed files already match this build.'; return }
if (Test-Path -LiteralPath $dest) {
    if (!(Select-String -LiteralPath (Join-Path $dest 'mod.yaml') -Pattern '^staticID:\s*OniStudio\.Live\s*$')) {
        throw 'Destination belongs to a different mod.'
    }
    $backup = Join-Path $env:LOCALAPPDATA ("OniStudio/ModBackups/" + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $backup -Force
    foreach ($name in $files) {
        $old = Join-Path $dest $name
        if (Test-Path -LiteralPath $old) { Copy-Item -LiteralPath $old -Destination $backup }
    }
    "Previous files copied to $backup"
}
$null = New-Item -ItemType Directory -Path $dest -Force
function Publish-ModFile([string]$From, [string]$To) {
    # Never truncate an assembly that may still be mapped by Unity. ONI owns
    # the reload decision. Its metadata is updated after the DLL is complete.
    $temp = $To + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::Copy($From, $temp)
        if ((Get-FileHash -LiteralPath $From).Hash -ne (Get-FileHash -LiteralPath $temp).Hash) { throw "Verification failed for $From." }
        if (Test-Path -LiteralPath $To -PathType Leaf) {
            $previous = $temp + '.previous'
            [IO.File]::Replace($temp, $To, $previous)
            try { [IO.File]::Delete($previous) }
            catch { Write-Warning "Previous file retained at $previous. $($_.Exception.Message)" }
        } else { [IO.File]::Move($temp, $To) }
    } finally {
        if (Test-Path -LiteralPath $temp) { [IO.File]::Delete($temp) }
    }
}
$published = @()
try {
    foreach ($name in $changes) {
        $src = (Resolve-Path -LiteralPath (Join-Path $Source $name)).Path
        $path = Join-Path (Resolve-Path -LiteralPath $dest).Path $name
        Publish-ModFile $src $path
        $published += $name
        if ((Get-FileHash -LiteralPath $src).Hash -ne (Get-FileHash -LiteralPath $path).Hash) { throw "Verification failed for $name." }
    }
} catch {
    foreach ($name in $published) {
        $path = Join-Path (Resolve-Path -LiteralPath $dest).Path $name
        if ($backup -and (Test-Path -LiteralPath (Join-Path $backup $name))) {
            Publish-ModFile (Join-Path $backup $name) $path
        } else { [IO.File]::Delete($path) }
    }
    throw
}
Get-Content (Join-Path $dest 'mod_info.yaml')
"Verified all three files in $dest"
