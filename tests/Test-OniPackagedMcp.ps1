#requires -Version 7.4
# Exercise a trusted, extracted server over its public stdio protocol.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Server,
    [Parameter(Mandatory)][string]$Save,
    [switch]$RequireDisconnected
)
$ErrorActionPreference = 'Stop'
$Server = (Resolve-Path -LiteralPath $Server).Path
$Save = (Resolve-Path -LiteralPath $Save).Path
$sourceHash = (Get-FileHash -LiteralPath $Save).Hash
$expectedVersion = ([xml](Get-Content -Raw "$PSScriptRoot/../src/OniStudio.Mcp/OniStudio.Mcp.csproj")).Project.PropertyGroup.Version
$catalog = 'categories','items','item'
$snapshots = 'save_colony','save_dupe','save_inventory'

function Invoke-PackagedServer([string[]]$Options, [object[]]$Calls) {
    $requests = @(
        @{jsonrpc='2.0';id=1;method='initialize';params=@{protocolVersion='2025-11-25';capabilities=@{};clientInfo=@{name='package-check';version='1'}}}
        @{jsonrpc='2.0';method='notifications/initialized'}
        @{jsonrpc='2.0';id=2;method='tools/list'}
    )
    foreach ($call in $Calls) {
        $requests += @{jsonrpc='2.0';id=$requests.Count;method='tools/call';params=$call}
    }
    $lines = $requests | ForEach-Object { ConvertTo-Json -InputObject $_ -Depth 12 -Compress }
    $rows = @($lines | & $Server @Options | ForEach-Object { ConvertFrom-Json -InputObject $_ -Depth 64 })
    if ($LASTEXITCODE -or $rows.Count -ne ($requests.Count - 1)) { throw 'Unexpected server exit or response count.' }
    for ($i=0; $i -lt $rows.Count; $i++) {
        if ($rows[$i].id -ne ($i+1) -or $rows[$i].jsonrpc -cne '2.0') { throw 'Unexpected JSON-RPC response.' }
    }
    $info = $rows[0].result.serverInfo
    if ($info.name -cne 'oni-studio' -or $info.version -cne $expectedVersion) { throw 'MCP handshake version mismatch.' }
    if (!$rows[1].result.tools.Count) { throw 'Missing tool list.' }
    return $rows
}

$plain = @(Invoke-PackagedServer @() @(@{name='item';arguments=@{id='MushBar'}}))
if (Compare-Object $catalog $plain[1].result.tools.name -CaseSensitive) { throw 'Unexpected catalog tools.' }
$item = $plain[2].result.content[0].text | ConvertFrom-Json -Depth 32
if ($item.id -cne 'MushBar' -or !$item.prefab) { throw 'Installed catalog item lookup failed.' }

$offline = @(Invoke-PackagedServer @('--save',$Save) @(
    @{name='save_colony';arguments=@{}}
    @{name='session_status';arguments=@{}}
))
if (Compare-Object ($catalog+$snapshots) $offline[1].result.tools.name -CaseSensitive) { throw 'Unexpected snapshot tools.' }
if ($offline[1].result.tools.Where({ !$_.annotations.readOnlyHint }).Count) { throw 'Snapshot advertised a write tool.' }
$colony = $offline[2].result.content[0].text | ConvertFrom-Json -Depth 32
if (!$colony.duplicants.Count -or !$colony.worlds.Count) { throw 'Use a populated colony with a living crew.' }
if ($offline[3].error.code -ne -32602 -or $offline[3].error.message -cne 'Unknown or disabled tool.') {
    throw 'Snapshot server failed to reject a live request.'
}

$live = @(Invoke-PackagedServer @('--live','--no-watch') @(@{name='session_status';arguments=@{}}))
$names = $live[1].result.tools.name
foreach ($tool in 'session_status','observe','track_meals','meal_target','critter_diet','plant_status','storage_at',
    'sweeper_reach','fluids','utilities_at','circuit_at','thermal_at','relocate','watch_create','replace_tile') {
    if ($tool -cnotin $names) { throw "Missing live tool $tool." }
}
if ($names.Where({ $_ -cin $snapshots }).Count) { throw 'Unexpected snapshot tools in live-only mode.' }
$status = ($live[2].result.content[0].text | ConvertFrom-Json -Depth 32).result
if ($status.connected -isnot [bool]) { throw 'Missing connection status.' }
if (!$status.connected -and ($status.scene -cne 'disconnected' -or $status.canLoad -ne $false)) {
    throw 'Invalid disconnected state.'
}
if ($RequireDisconnected -and $status.connected) { throw 'Disconnect the mod for the disconnected test.' }
if ((Get-FileHash -LiteralPath $Save).Hash -cne $sourceHash) { throw 'The input save changed.' }
[pscustomobject]@{
    Version=$expectedVersion; CatalogTools=$plain[1].result.tools.Count; SnapshotTools=$offline[1].result.tools.Count
    LiveTools=$names.Count; Connected=$status.connected; Worlds=$colony.worlds.Count; Crew=$colony.duplicants.Count
    OriginalUnchanged=$true
}
