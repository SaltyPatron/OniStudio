#requires -Version 7.2
# Inspect the actual ZIP central directory before upload. No extraction or assembly loading.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Server,
    [string]$Editor,
    [string]$Mod,
    [string]$Bundle
)
$ErrorActionPreference = 'Stop'
if ([bool]$Mod -ne [bool]$Bundle) { throw 'Check the mod and LiveTools bundle together.' }

function Assert-ReleaseMod([IO.Stream]$InputStream) {
    $memory = [IO.MemoryStream]::new()
    try {
        $InputStream.CopyTo($memory)
        $memory.Position = 0
        $pe = [Reflection.PortableExecutable.PEReader]::new($memory)
        try {
            $reader = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            if ($reader.GetString($reader.GetAssemblyDefinition().Name) -cne 'OniStudioLive') {
                throw 'Unexpected mod assembly.'
            }
            foreach ($handle in $reader.MethodDefinitions) {
                if ($reader.GetString($reader.GetMethodDefinition($handle).Name) -ceq 'CheckForUpdate') {
                    throw 'Development loader detected in release package.'
                }
            }
        } finally { $pe.Dispose() }
    } finally { $memory.Dispose() }
}

function Read-PackageHashes([string]$Path, [string[]]$Allowed) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    $hashes = @{}
    try {
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if ($name -cnotin $Allowed -or $hashes.ContainsKey($name) -or !$entry.Length) {
                throw "Unexpected, duplicate or empty entry in $Path ($name)."
            }
            $stream = $entry.Open()
            try { $hashes[$name] = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($name -ceq 'OniStudioLive/OniStudioLive.dll') {
                $stream = $entry.Open()
                try { Assert-ReleaseMod $stream } finally { $stream.Dispose() }
            }
        }
        foreach ($name in $Allowed) {
            if (!$hashes.ContainsKey($name)) { throw "Missing entry in $Path ($name)." }
        }
    } finally { $zip.Dispose() }
    Write-Host "Verified $($hashes.Count) files in $Path"
    return $hashes
}

$serverFiles = @(
    'McpTool/OniSave.dll', 'McpTool/OniStudio.Mcp.dll', 'McpTool/OniStudio.Mcp.exe',
    'McpTool/OniStudio.Mcp.deps.json', 'McpTool/OniStudio.Mcp.runtimeconfig.json',
    'McpTool/System.Security.Permissions.dll', 'McpTool/System.Windows.Extensions.dll',
    'McpTool/runtimes/win/lib/net8.0/System.Windows.Extensions.dll',
    'Invoke-OniTool.ps1', 'Measure-OniUsage.ps1', 'Invoke-OniShow.ps1', 'Export-OniReplay.ps1',
    'README.md', 'player.html', 'LICENSE'
)
$serverHashes = Read-PackageHashes $Server $serverFiles
if ($Editor) {
    $null = Read-PackageHashes $Editor @('OniStudio.exe','LICENSE','README.md')
}
if ($Mod) {
    $modFiles = 'OniStudioLive/OniStudioLive.dll', 'OniStudioLive/mod.yaml', 'OniStudioLive/mod_info.yaml'
    $modHashes = Read-PackageHashes $Mod $modFiles
    $combined = Read-PackageHashes $Bundle ($modFiles + $serverFiles + 'install.ps1')
    foreach ($standalone in $serverHashes, $modHashes) {
        foreach ($name in $standalone.Keys) {
            if ($combined[$name] -cne $standalone[$name]) { throw "Bundle differs from standalone package for $name." }
        }
    }
}
