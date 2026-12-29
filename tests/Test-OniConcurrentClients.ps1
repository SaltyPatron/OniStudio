#requires -Version 7.4
# Use a paused test colony. Advances the simulation by about two seconds.
[CmdletBinding()]
param([string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/OniLiveClient.ps1" -LiveProfile play
$first = $client
$second = $null
$owner = [guid]::NewGuid().ToString('N')
$target = $null
$running = $false
try {
    Initialize-Client
    $s = Invoke-Serial session_status
    if (!$s.paused -or !$s.canPlay -or !$s.compatible -or $s.profile -cne 'play') { throw 'Need a paused playable colony.' }
    $second = Start-OniTestClient
    $client = $second
    Initialize-Client
    $t = Invoke-Serial session_status
    if (!$s.handlerId -or $s.handlerId -cne $t.handlerId -or $first.Id -eq $second.Id) { throw 'Expected two clients of the same handler.' }
    $at = (Invoke-Serial observe).seconds + 2
    $client = $first
    $watch = Invoke-Serial watch_create @{owner=$owner;sampleSeconds=0;pause=$true;conditions=@(
        @{metric='seconds';op='gte';value=$at}
    )}
    $target = @{owner=$owner;watchId=$watch.id}
    Send-Call 'shared-id' wait_for_watch_id ($target + @{timeoutSeconds=10;includeStatus=$true;compact=$true;precision=3})
    $client = $second
    Send-Call 'wrong' watch_cancel @{owner="other-$owner";watchId=$watch.id}
    $bad = Receive-Packet
    if (!$bad.result.isError -or $bad.result.content[0].text -notlike '*Unknown watch*') { throw 'Unrelated owner accepted.' }
    if ((Invoke-Serial watch_read $target).state -ne 'watching') { throw 'Watch was interrupted.' }
    $running = $true
    Send-Call 'shared-id' resume @{}
    $resume = Receive-Packet
    if ($resume.id -cne 'shared-id' -or (Read-Payload $resume).paused -ne $false) { throw 'Second client could not resume.' }
    $client = $first
    $response = Receive-Packet
    $result = Read-Payload $response
    if ($response.id -cne 'shared-id' -or $result.id -cne $watch.id -or $result.timedOut -or
        $result.state -cne 'triggered' -or !$result.colony.paused -or !$result.colony.crew.Count -or
        $result.colony.seconds -ne $result.hit.seconds) { throw 'First client did not see a paused watch and matching colony read.' }
    $running = $false
    $otherId = $second.Id
    $client = $second
    Close-Client
    $second = $null
    $client = $first
    if ((Invoke-Serial watch_read $target).state -cne 'triggered' -or !(Invoke-Serial observe).paused) { throw 'Client shutdown disconnected the game.' }
    [pscustomobject]@{ WaitingProcess=$first.Id; PlayingProcess=$otherId; SameRequestId=$true
        PausedAt=$result.hit.seconds; Crew=$result.colony.crew.Count; FirstSurvivedSecondExit=$true }
} finally {
    if ($second) { $client = $second; Close-Client }
    $client = $first
    try {
        if ($running) { $null = Invoke-Serial pause }
        if ($target) {
            $null = Invoke-Serial watch_cancel $target
            $null = Invoke-Serial watch_forget $target
        }
    } finally { Close-Client }
}
