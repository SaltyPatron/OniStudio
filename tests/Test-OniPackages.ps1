#requires -Version 7.2
# Inspect the actual ZIP central directory before upload. No extraction or assembly loading.
[CmdletBinding()]
param(
    [string]$Server,
    [string]$Editor,
    [string]$EditorChecksums,
    [string]$Mod,
    [string]$Bundle,
    [string]$LiveChecksums
)
$ErrorActionPreference = 'Stop'
if (!$Editor -and !$Server) { throw 'Provide an editor or server archive.' }
if ($EditorChecksums -and !$Editor) { throw 'Provide the editor ZIP for checksum verification.' }
if ($Mod -and !$Server) { throw 'Provide the matching standalone MCP archive for the bundle comparison.' }
if ([bool]$Mod -ne [bool]$Bundle) { throw 'Check the mod and LiveTools bundle together.' }
if ($LiveChecksums -and !$Mod) { throw 'Provide all three companion archives for checksum verification.' }

function Assert-PackageChecksums([string]$File, [string[]]$Archives, [hashtable]$Embedded = @{}) {
    $expected = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($archive in $Archives) {
        $expected.Add((Split-Path -Leaf $archive), (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash)
    }
    foreach ($entry in $Embedded.GetEnumerator()) { $expected.Add($entry.Key, $entry.Value) }
    foreach ($line in Get-Content -LiteralPath $File) {
        if ($line -cnotmatch '^([a-fA-F0-9]{64})  (.+)$' -or !$expected.ContainsKey($Matches[2]) -or
            $expected[$Matches[2]] -ne $Matches[1]) { throw "Invalid checksum entry in $File" }
        $null = $expected.Remove($Matches[2])
    }
    if ($expected.Count) { throw "Missing digest for $($expected.Keys -join ', ')" }
}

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
if ($Server) { $serverHashes = Read-PackageHashes $Server $serverFiles }
if ($Editor) {
    $editorHashes = Read-PackageHashes $Editor @('OniStudio.exe','LICENSE','README.md')
    if ($EditorChecksums) {
        Assert-PackageChecksums $EditorChecksums $Editor @{'OniStudio.exe'=$editorHashes['OniStudio.exe']}
        Write-Host 'Verified the ZIP and embedded editor executable against the release checksums.'
    }
}
if ($Mod) {
    $modFiles = 'OniStudioLive/OniStudioLive.dll', 'OniStudioLive/mod.yaml', 'OniStudioLive/mod_info.yaml'
    $modHashes = Read-PackageHashes $Mod $modFiles
    $combined = Read-PackageHashes $Bundle ($modFiles + $serverFiles + 'install.ps1')
    if ($LiveChecksums) {
        Assert-PackageChecksums $LiveChecksums @($Server, $Mod, $Bundle)
        Write-Host 'Verified all three companion archives against the release checksums.'
    }
    foreach ($standalone in $serverHashes, $modHashes) {
        foreach ($name in $standalone.Keys) {
            if ($combined[$name] -cne $standalone[$name]) { throw "Bundle differs from standalone package for $name." }
        }
    }
}
