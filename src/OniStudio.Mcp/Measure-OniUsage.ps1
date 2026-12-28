# PowerShell 7. Reads only Codex accounting records for the invoking thread.
[CmdletBinding()]
param(
    [string]$Log,
    [long]$After = 0,
    [long]$Through = [long]::MaxValue,
    [switch]$Thread,
    [decimal]$InputPerMillion,
    [decimal]$CachedPerMillion,
    [decimal]$OutputPerMillion,
    [long]$LongContextThreshold,
    [decimal]$LongInputPerMillion,
    [decimal]$LongCachedPerMillion,
    [decimal]$LongOutputPerMillion
)
$ErrorActionPreference = 'Stop'
if (!$Log) {
    if (!$env:CODEX_THREAD_ID) { throw 'Run inside a Codex thread or supply -Log with its rollout JSONL path.' }
    $homeDir = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME '.codex' }
    $files = @(Get-ChildItem -LiteralPath (Join-Path $homeDir 'sessions') -Recurse -File -Filter "*$($env:CODEX_THREAD_ID).jsonl")
    if ($files.Count -ne 1) { throw 'Cannot uniquely identify the current thread log. Supply -Log.' }
    $Log = $files[0].FullName
}
$rates = @('InputPerMillion','CachedPerMillion','OutputPerMillion' | Where-Object { $PSBoundParameters.ContainsKey($_) })
if ($rates.Count -notin 0,3) { throw 'Supply all three rates per million tokens or omit them all.' }
$tier = @('LongContextThreshold','LongInputPerMillion','LongCachedPerMillion','LongOutputPerMillion' |
    Where-Object { $PSBoundParameters.ContainsKey($_) })
if ($tier.Count -and ($tier.Count -ne 4 -or !$rates.Count -or $LongContextThreshold -lt 1)) {
    throw 'Supply base rates, a positive long-context threshold and all three long-context rates.'
}
foreach ($rate in ($rates + $tier)) {
    if ($PSBoundParameters[$rate] -lt 0) { throw "Negative rate for $rate." }
}
if ($After -lt 0 -or $Through -le $After) { throw 'Choose an interval (After, Through].' }
$stream = [IO.File]::Open((Resolve-Path -LiteralPath $Log).Path, 'Open', 'Read', 'ReadWrite, Delete')
$reader = [IO.StreamReader]::new($stream)
$rows = [Collections.Generic.List[object]]::new()
try {
    while ($null -ne ($line = $reader.ReadLine())) {
        if (!$line.Contains('"type":"token_usage_record"')) { continue }
        $record = ConvertFrom-Json -InputObject $line -AsHashtable
        if ($record.type -ne 'token_usage_record' -or $record.ordinal -le $After -or $record.ordinal -gt $Through) { continue }
        if (!$record.payload.usage) { throw "Missing usage at ordinal $($record.ordinal)." }
        $rows.Add($record)
    }
} finally { $reader.Dispose() }
if (!$rows.Count) { throw 'No token_usage_record entries in this interval.' }
if (!$Thread -and !$After -and !$PSBoundParameters.ContainsKey('Through')) {
    $turn = $rows[-1].payload.turn_id
    $rows = @($rows | Where-Object { $_.payload.turn_id -eq $turn })
}
[long]$inputCount = 0
[long]$cached = 0
[long]$outputCount = 0
[long]$reasoning = 0
[long]$writes = 0
[long]$maxInput = 0
[int]$longResponses = 0
[decimal]$costInput = 0
[decimal]$costCached = 0
[decimal]$costOutput = 0
$models = [ordered]@{}
foreach ($row in $rows) {
    $u = $row.payload.usage
    $model = if ($row.payload.model) { $row.payload.model } else { 'unknown' }
    $models[$model] += 1
    if ($null -eq $u.input_tokens -or $null -eq $u.output_tokens -or $null -eq $u.cached_input_tokens -or
        $u.input_tokens -lt $u.cached_input_tokens -or $u.cached_input_tokens -lt 0 -or $u.output_tokens -lt 0) {
        throw "Incomplete or inconsistent token counts at ordinal $($row.ordinal)."
    }
    $maxInput = [Math]::Max($maxInput,[long]$u.input_tokens)
    if ($rates.Count) {
        $long = $tier.Count -and $u.input_tokens -gt $LongContextThreshold
        if ($long) { $longResponses++ }
        $costInput += ($u.input_tokens - $u.cached_input_tokens) * ($long ? $LongInputPerMillion : $InputPerMillion)
        $costCached += $u.cached_input_tokens * ($long ? $LongCachedPerMillion : $CachedPerMillion)
        $costOutput += $u.output_tokens * ($long ? $LongOutputPerMillion : $OutputPerMillion)
    }
    $inputCount += $u.input_tokens
    $cached += $u.cached_input_tokens
    $outputCount += $u.output_tokens
    $reasoning += $u.reasoning_output_tokens
    $writes += $u.cache_write_input_tokens
}
$result = [ordered]@{
    firstOrdinal=$rows[0].ordinal; throughOrdinal=$rows[-1].ordinal; responses=$rows.Count
    input=$inputCount; cachedInput=$cached; uncachedInput=$inputCount-$cached; cacheWrites=$writes
    output=$outputCount; reasoningIncludedInOutput=$reasoning; total=$inputCount+$outputCount
    maxInputPerResponse=$maxInput; models=$models
}
if ($rates.Count) {
    if ($writes) { throw 'Cache writes need separate pricing on this log.' }
    if ($models.Count -gt 1) { throw 'Separate the model intervals before applying a single rate card.' }
    if ($tier.Count) {
        $result.longContextThreshold = $LongContextThreshold
        $result.longResponses = $longResponses
    }
    $result.inputCost = $costInput/1000000
    $result.cachedCost = $costCached/1000000
    $result.outputCost = $costOutput/1000000
    $result.estimatedCost = ($costInput+$costCached+$costOutput)/1000000
}
[PSCustomObject]$result
