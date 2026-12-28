#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$Live,
    [string[]]$Registries = @(),
    [string]$Probe = "$PSScriptRoot/bin/Release/net10.0/OniSave.Probe.exe",
    [string]$Bridge = "$PSScriptRoot/../../artifacts/OniStudioLive/OniStudioLive.dll",
    [string]$Server = "$PSScriptRoot/../../artifacts/McpTool/OniStudio.Mcp.exe"
)
$ErrorActionPreference = 'Stop'
if ($Registries.Count -and !$Live) { throw 'Registry export requires -Live.' }
foreach ($file in $Probe, $Bridge, $Server) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Build the probe and LiveTools first. Missing $file" }
}
$folder = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
$client = Join-Path $PSScriptRoot '../OniStudio.Mcp/Invoke-OniTool.ps1'
function Write-Report([string]$File, $Data) {
    ConvertTo-Json -InputObject $Data -Depth 48 | Set-Content -LiteralPath (Join-Path $folder $File) -Encoding utf8
}

$path = Join-Path $folder 'installed.json'
& $Probe --inventory $path $Bridge | Out-Host
if ($LASTEXITCODE) { throw 'Installed metadata scan failed.' }
$index = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
$tools = @(& $client -Name tools/list -Server $Server)
if (!$tools.Count) { throw 'No MCP tool definitions returned.' }
Write-Report 'tools.json' $tools
$observed = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
$runtime = $null
if ($Live) {
    $runtime = (& $client -Name runtime_inventory -Server $Server).result
    Write-Report 'runtime.json' $runtime
    if ($runtime.modules.Count -ne $index.modules.Count) { throw 'Runtime game module count differs from disk.' }
    foreach ($module in $index.modules) {
        $match = @($runtime.modules | Where-Object name -CEQ $module.name)
        if ($match.Count -ne 1 -or $match[0].mvid -ne $module.mvid) {
            throw "Module mismatch for $($module.name). Installed $($module.mvid), running $($match.mvid). Comparison stopped."
        }
    }
    foreach ($item in $runtime.machines) { $null = $observed.Add($item.type) }
    foreach ($world in $runtime.worlds) {
        foreach ($d in $world.diagnostics) { $null = $observed.Add($d.type) }
    }
    foreach ($set in $runtime.registries) {
        if ($null -ne $set.count) { $null = $observed.Add($set.type) }
    }
    if ($Registries.Count) {
        $export = foreach ($field in $Registries) {
            $set = $runtime.registries | Where-Object field -CEQ $field
            if ($null -eq $set.count) { throw "Missing or uninitialized registry $field." }
            $page = (& $client -Name registry_entries -Server $Server -Arguments @{
                field=$field; offset=0; count=[Math]::Max(1, [int]$set.count)
            }).result
            if ($page.field -cne $field -or $page.entries.Count -ne $set.count -or $null -ne $page.next) {
                throw "Registry contents changed or response incomplete for $field."
            }
            $page
        }
        Write-Report 'registries.json' @($export)
    }
}

# Counts overlap. Only registries, dupe machines and world diagnostics are
# sampled at runtime. No absence claim for other categories is possible here.
$kinds = [Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::Ordinal)
$outside = [Collections.Generic.SortedSet[string]]::new($observed, [StringComparer]::Ordinal)
$references = 0
$unclassified = 0
foreach ($type in $index.types) {
    $seen = $outside.Remove($type.key)
    if ($type.bridgeMembers.Count) { $references++ }
    if (!$type.categories.Count) { $unclassified++ }
    if ($type.abstract) { continue }
    foreach ($kind in $type.categories) {
        if (!$kinds.ContainsKey($kind)) {
            $kinds[$kind] = [ordered]@{ declared=0; directMemberReferences=0 }
            if ($Live -and $kind -cin 'diagnostic','resourceSet','stateMachine') {
                $kinds[$kind].observed = [Collections.Generic.List[string]]::new()
                $kinds[$kind].unobserved = [Collections.Generic.List[string]]::new()
            }
        }
        $row = $kinds[$kind]
        $row.declared++
        if ($type.bridgeMembers.Count) { $row.directMemberReferences++ }
        if ($null -ne $row.observed) {
            if ($seen) { $row.observed.Add($type.key) } else { $row.unobserved.Add($type.key) }
        }
    }
}
$summary = [ordered]@{
    modules=$index.modules; compiledBridge=$index.bridge; live=[bool]$Live
    typeCount=$index.types.Count; unclassified=$unclassified; typesWithDirectMemberReferences=$references
    gameHashes=$index.gameHashes.Count; concreteTypes=$kinds
    readTools=@($tools.Where({$_.annotations.readOnlyHint -eq $true}).name)
    writeTools=@($tools.Where({$_.annotations.readOnlyHint -eq $false}).name)
}
if ($Live) {
    $summary.runtimeOnlyTypes = @($outside)
    $summary.host = $runtime.host
    $summary.handler = $runtime.handler
    $summary.sameHostBinary = $runtime.host.mvid -eq $index.bridge.mvid
    $summary.sameHandlerBinary = $runtime.handler.mvid -eq $index.bridge.mvid
}
Write-Report 'coverage.json' $summary
Get-Item -LiteralPath (Join-Path $folder 'coverage.json')
