[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Name,
    [hashtable]$Arguments = @{},
    [string]$Server
)
$ErrorActionPreference = "Stop"
if (!$Server) {
    $Server = Join-Path $PSScriptRoot 'McpTool/OniStudio.Mcp.exe'
    if (!(Test-Path -LiteralPath $Server)) { $Server = Join-Path $PSScriptRoot '../../artifacts/McpTool/OniStudio.Mcp.exe' }
}
$requests = @(
    @{jsonrpc="2.0";id=1;method="initialize";params=@{protocolVersion="2025-11-25";capabilities=@{};clientInfo=@{name='OniStudio-check';version='1.0'}}},
    @{jsonrpc="2.0";method="notifications/initialized"},
    @{jsonrpc="2.0";id=2;method="tools/list"}
)
if ($Name -ne 'tools/list') {
    $requests += @{jsonrpc="2.0";id=3;method="tools/call";params=@{name=$Name;arguments=$Arguments}}
}
$lines = $requests | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 12 }
$responses = @($lines | & $Server --live --no-watch | ForEach-Object { ConvertFrom-Json -InputObject $_ -Depth 40 })
if ($LASTEXITCODE -ne 0 -or $responses.Count -ne $requests.Count - 1) { throw 'Unexpected MCP response count or exit status.' }
foreach ($message in $responses) {
    if ($message.error) { throw $message.error.message }
    if ($message.jsonrpc -ne '2.0') { throw 'Invalid JSON-RPC version.' }
}
if ($responses[0].result.serverInfo.name -ne 'oni-studio' -or $responses[1].id -ne 2) { throw 'Unexpected MCP handshake.' }
if ($Name -eq 'tools/list') { return $responses[1].result.tools }
if ($Name -notin $responses[1].result.tools.name -or $responses[2].id -ne 3) { throw 'Unexpected MCP tool response.' }
$payload = $responses[2].result.content[0].text
if ($responses[2].result.isError) { throw $payload }
$reply = ConvertFrom-Json -InputObject $payload -Depth 40 -NoEnumerate
if ($reply.error) { throw $reply.error }
$reply
