#requires -Version 7.2
# Read-only. Run against a paused game with a living duplicant and at least
# one visible global job in the selected duplicant's most recent search.
[CmdletBinding()]
param([string]$Server, [int]$Dupe)
$ErrorActionPreference = 'Stop'
$client = Join-Path $PSScriptRoot '../src/OniStudio.Mcp/Invoke-OniTool.ps1'
function Read-OniEvidence([string]$Name, [hashtable]$Arguments = @{}) {
    (& $client -Name $Name -Arguments $Arguments -Server $Server).result
}
function Assert-OniRejection([string]$Name, [hashtable]$Arguments, [string]$Message) {
    try { $null = Read-OniEvidence $Name $Arguments }
    catch { if ($_.Exception.Message -notlike $Message) { throw }; return }
    throw "Expected $Name to reject invalid input."
}

$before = Read-OniEvidence observe
if (!$before.paused) { throw 'Pause before comparing snapshots.' }
if (!$PSBoundParameters.ContainsKey('Dupe')) {
    $Dupe = ($before.duplicants | Where-Object world -eq $before.world | Select-Object -First 1).id
}
if (!$Dupe) { throw 'Choose a living duplicant on the active world.' }
$runtime = Read-OniEvidence runtime_inventory
$world = $runtime.worlds | Where-Object id -eq $before.world
$id = 'TrappedDuplicantDiagnostic'
if ($world.diagnostics.id -cnotcontains $id) { throw "Run on a world with $id." }
$entry = Read-OniEvidence diagnostic @{world=$before.world; id=$id}
$full = (Read-OniEvidence diagnostics @{world=$before.world}).diagnostics.result | Where-Object id -CEQ $id
if ($entry.id -cne $id -or $entry.world -ne $before.world -or
    ($entry | ConvertTo-Json -Depth 12) -cne ($full | ConvertTo-Json -Depth 12)) { throw 'Diagnostic differs across tools.' }
Assert-OniRejection diagnostic @{world=$before.world; id=$id.ToLowerInvariant()} '*Unknown diagnostic*'

$registry = $runtime.registries | Where-Object field -CEQ ChoreTypes
$first = Read-OniEvidence registry_entries @{field='ChoreTypes'; offset=0; count=1}
$rest = Read-OniEvidence registry_entries @{field='ChoreTypes'; offset=$first.next; count=$first.total}
if ($first.total -ne $registry.count -or $first.next -ne 1 -or $rest.entries[0].index -ne 1 -or
    $rest.entries.Count + 1 -ne $first.total -or $null -ne $rest.next) { throw 'Registry page mismatch.' }
Assert-OniRejection registry_entries @{field='choretypes'; offset=0; count=1} '*Unknown field*'
Assert-OniRejection registry_entries @{field='ChoreTypes'; offset=($first.total + 1); count=1} '*offset*'
$prefab = Read-OniEvidence prefab_components @{prefab='MicrobeMusher'}
if ($prefab.components -cnotcontains 'Assembly-CSharp::ComplexFabricatorWorkable') { throw 'Missing workable on Microbe Musher.' }
Assert-OniRejection prefab_components @{prefab='microbemusher'} '*Unknown registered prefab*'

$query = @{dupe=$Dupe; source='lastSearch'; offset=0; count=1}
$head = Read-OniEvidence chore_evidence $query
$query.count = [Math]::Max(1, [int]$head.total)
$snapshot = Read-OniEvidence chore_evidence $query
if (!$snapshot.entries.Count -or $snapshot.entries.Count -ne $snapshot.total -or $null -ne $snapshot.next -or
    $snapshot.entries[0].record.choreId -ne $head.entries[0].record.choreId) { throw 'Missing or inconsistent search records.' }
$success = Read-OniEvidence chore_evidence @{dupe=$Dupe; source='lastSuccessfulSearch'; offset=0; count=1}
if ($success.current.id -ne $snapshot.current.id) { throw 'Current assignment changed across searches.' }
$match = $null
foreach ($row in $snapshot.entries) {
    $target = $row.job.target
    if (!$target -or $row.record.resolution -cne 'currentList') { continue }
    $site = Read-OniEvidence chores_at @{x=$target.x; y=$target.y; dupe=$Dupe}
    $match = $site.jobs | Where-Object { $_.job.id -eq $row.job.id } | Select-Object -First 1
    if (!$match) { continue }
    if ($match.conditions[$row.record.failedPreconditionId] -cne $row.record.condition -or
        $match.lastSearch.condition -cnotcontains $row.record.condition) { throw 'Failure evidence differs at target.' }
    break
}
if (!$match) { throw 'No visible global job with a recorded failure to cross-check.' }
Assert-OniRejection chore_evidence @{dupe=$Dupe; source='unknown'; offset=0; count=1} '*Choose lastSearch*'
Assert-OniRejection chore_evidence @{dupe=[int]::MaxValue; source='lastSearch'; offset=0; count=1} '*No living duplicant*'
$repeat = Read-OniEvidence chore_evidence $query
$after = Read-OniEvidence observe
if (!$after.paused -or $after.seconds -ne $before.seconds -or
    ($snapshot | ConvertTo-Json -Depth 15) -cne ($repeat | ConvertTo-Json -Depth 15)) { throw 'Simulation or search changed.' }
[pscustomobject]@{
    seconds=$after.seconds; world=$world.id; diagnostic=$entry.id; choreTypes=$first.total
    recorded=$snapshot.total; targetJob=$match.job.type; condition=$row.record.condition
}
