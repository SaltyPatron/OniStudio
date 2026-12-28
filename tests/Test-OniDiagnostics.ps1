# PowerShell 7. Read-only integration test against a paused, connected colony.
# Build src/OniStudio.LiveMod/package.ps1 first. Pass -World to inspect another world.
[CmdletBinding()]
param([int]$World, [string]$Server)
$ErrorActionPreference = 'Stop'
$client = Join-Path $PSScriptRoot '../src/OniStudio.Mcp/Invoke-OniTool.ps1'
function Read-ColonyTool([string]$Name, [hashtable]$Arguments = @{}) {
    (& $client -Name $Name -Arguments $Arguments -Server $Server).result
}

$cluster = Read-ColonyTool cluster_status
if (!$cluster.paused) { throw 'Pause the game for consistent cross-tool comparisons.' }
if (!$PSBoundParameters.ContainsKey('World')) { $World = $cluster.active }
$summary = $cluster.worlds | Where-Object id -eq $World
if (!$summary) { throw 'Choose a discovered world from cluster_status.' }
$details = Read-ColonyTool diagnostics @{world=$World}
$notices = Read-ColonyTool notifications
if (!$details.diagnostics.Count -or $details.world -ne $World) { throw 'No diagnostics for the selected world.' }
$results = @($details.diagnostics.result)
foreach ($result in $results) {
    if (!$result.id -or $result.world -ne $World) { throw 'Diagnostic lost its identity or world.' }
    $matchesInSummary = @($summary.alerts | Where-Object id -ceq $result.id)
    if ($result.alert -eq $true) {
        if ($matchesInSummary.Count -ne 1 -or $matchesInSummary[0].opinion -cne $result.opinion -or
            $matchesInSummary[0].target.id -ne $result.target.id) { throw "Alert mismatch for $($result.id)." }
    } elseif ($matchesInSummary.Count) { throw "Unexpected alert for $($result.id)." }
}
if ($summary.alerts.Count -ne @($results | Where-Object alert -eq $true).Count) { throw 'Unknown summary alert.' }
foreach ($item in ($notices.active + $notices.pending)) {
    if ($item.type -cnotin $notices.types) { throw "Unrecognized notification type $($item.type)." }
}
if ($details.seconds -ne $cluster.seconds -or $notices.seconds -ne $cluster.seconds) {
    throw 'Simulation advanced between observations.'
}
try {
    $null = Read-ColonyTool diagnostics @{world=[int]::MaxValue}
    throw 'Accepted a missing world.'
} catch {
    if ($_.Exception.Message -notlike '*Unknown or undiscovered world*') { throw }
}
[pscustomobject]@{
    world=$World; seconds=$details.seconds; diagnostics=$results.Count; alerts=$summary.alerts.Count
    activeNotifications=$notices.active.Count; pendingNotifications=$notices.pending.Count
}
