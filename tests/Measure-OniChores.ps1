#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][int]$Dupe,
      [Parameter(Mandatory)][int]$X,
      [Parameter(Mandatory)][int]$Y,
      [ValidateRange(1, [int]::MaxValue)][int]$Samples=30,
      [ValidateRange(1, [int]::MaxValue)][int]$PageSize=10,
      [string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe")
$ErrorActionPreference='Stop'
. "$PSScriptRoot/OniLiveClient.ps1"
try {
    Initialize-Client
    $scene = Invoke-Serial observe
    if (!$scene.paused) { throw 'Pause before timing a fixed game state.' }
    $queries = @(
        @{name='chores_at';params=@{dupe=$Dupe;x=$X;y=$Y}}
        @{name='chore_evidence';params=@{dupe=$Dupe;source='lastSearch';offset=0;count=$PageSize}}
    )
    foreach ($q in $queries) {
        $first = Invoke-Serial $q.name $q.params
        $rows = if ($q.name -eq 'chores_at') { $first.jobs.Count } else { $first.entries.Count }
        if (!$rows) { throw "Select a nonempty site and search. No rows in $($q.name)." }
        $times = foreach ($i in 1..$Samples) {
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $result = Invoke-Serial $q.name $q.params
            $clock.Stop()
            if ($result.readSeconds -ne $first.readSeconds -or $result.dupe -ne $Dupe -or
                $result.jobs.Count -ne $first.jobs.Count -or $result.entries.Count -ne $first.entries.Count) {
                throw 'Worker, game time or row count changed.'
            }
            [pscustomobject]@{ms=$clock.Elapsed.TotalMilliseconds; bytes=$script:replyBytes}
        }
        $ordered = @($times.ms | Sort-Object)
        [pscustomobject]@{
            name=$q.name; crew=$scene.duplicants.Count; rows=$rows; samples=$Samples
            medianMs=($ordered[[math]::Floor(($Samples-1)/2)] + $ordered[[math]::Floor($Samples/2)])/2
            p95Ms=$ordered[[math]::Ceiling($Samples*0.95)-1]
            minBytes=($times.bytes|Measure-Object -Minimum).Minimum
            maxBytes=($times.bytes|Measure-Object -Maximum).Maximum
        }
    }
} finally { Close-Client }
