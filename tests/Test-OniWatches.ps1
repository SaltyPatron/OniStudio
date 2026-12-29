#requires -Version 7.2
# Advances a paused test colony and pauses again. Use one real stdio connection.
[CmdletBinding()]
param([string]$Server = "$PSScriptRoot/../artifacts/McpTool/OniStudio.Mcp.exe")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/OniLiveClient.ps1"
$owner = [guid]::NewGuid().ToString('N')
$watchIds = [Collections.Generic.List[string]]::new()
$running = $false
function New-TimeWatch([double]$Target, [bool]$Pause) {
    $w = Invoke-Serial watch_create @{owner=$owner;sampleSeconds=0;pause=$Pause;conditions=@(
        @{metric='seconds';op='gte';value=$Target}
    )}
    $watchIds.Add($w.id)
    if ($w.state -cne 'watching') { throw "Unexpected initial watch state $($w.state)." }
    return $w.id
}
try {
    Initialize-Client
    $scene = Invoke-Serial observe
    if (!$scene.paused -or $scene.dialog) { throw 'Start in a paused, playable colony.' }
    $pending = New-TimeWatch ($scene.seconds + 600) $false
    $identity = @{owner=$owner;watchId=$pending}
    Send-Call 'wait' wait_for_watch_id ($identity + @{timeoutSeconds=12})
    $clock = [Diagnostics.Stopwatch]::StartNew()
    if ((Invoke-Serial resume).paused) { throw 'Resume did not take effect.' }
    $running = $true
    $status = Invoke-Serial colony_status
    if ($status.paused) { throw 'Status read did not observe a running colony.' }
    if (!(Invoke-Serial pause).paused) { throw 'Pause did not take effect.' }
    $running = $false
    $pauseMs = $clock.Elapsed.TotalMilliseconds
    Send-Call 'cancel' watch_cancel $identity
    $replies = @{}
    foreach ($i in 1..2) {
        $packet = Receive-Packet
        $replies[$packet.id] = Read-Payload $packet
    }
    foreach ($key in 'cancel','wait') {
        if ($replies[$key].id -cne $pending -or $replies[$key].state -cne 'cancelled') { throw "Wrong reply to $key." }
    }
    $now = (Invoke-Serial observe).seconds
    $left = New-TimeWatch ($now + 2) $true
    $right = New-TimeWatch ($now + 2) $true
    $leftArgs = @{watchId=$left;owner=$owner}
    $rightArgs = @{watchId=$right;owner=$owner}
    Send-Call 'wrong' watch_cancel @{owner="$owner-other";watchId=$left}
    $bad = Receive-Packet
    if ($bad.id -cne 'wrong' -or !$bad.result.isError -or $bad.result.content[0].text -notlike '*Unknown watch*') {
        throw 'Wrong owner was not rejected.'
    }
    Send-Call 'withdraw' wait_for_watch_id ($leftArgs + @{timeoutSeconds=12})
    Send-Packet @{jsonrpc='2.0';method='notifications/cancelled';params=@{requestId='withdraw'}}
    $timeout = Invoke-Serial wait_for_watch_id ($rightArgs + @{timeoutSeconds=1})
    if (!$timeout.timedOut -or $timeout.state -cne 'watching') { throw 'Timeout changed watch state.' }
    Send-Call 'left' wait_for_watch_id ($leftArgs + @{timeoutSeconds=12})
    Send-Call 'right' wait_for_watch_id ($rightArgs + @{timeoutSeconds=12})
    $running = $true
    Send-Call 'play' resume @{}
    $results = @{}
    foreach ($i in 1..3) {
        $packet = Receive-Packet
        $results[$packet.id] = Read-Payload $packet
    }
    if ($results.left.id -cne $left -or $results.right.id -cne $right -or !$results.ContainsKey('play') -or
        $results.left.state -cne 'triggered' -or $results.right.state -cne 'triggered' -or
        $results.left.hit.seconds -ne $results.right.hit.seconds -or !(Invoke-Serial observe).paused) {
        throw 'Simultaneous watches did not match on the same paused game frame.'
    }
    $running = $false
    [pscustomobject]@{
        crew=$scene.duplicants.Count; resumeStatusPauseMs=$pauseMs; waitingDuringPause=$true
        cancelled=$replies.wait.state; timeoutPreserved=$timeout.timedOut; simultaneousSeconds=$results.left.hit.seconds
    }
} finally {
    try {
        if ($running) { $null = Invoke-Serial pause }
        foreach ($id in $watchIds) {
            $argsForWatch = @{owner=$owner;watchId=$id}
            $null = Invoke-Serial watch_cancel $argsForWatch
            $null = Invoke-Serial watch_forget $argsForWatch
        }
        if ($watchIds.Count -and @(Invoke-Serial watch_list @{owner=$owner}).Count) { throw 'Watch cleanup failed.' }
    } finally {
        Close-Client
    }
}
