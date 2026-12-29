# Shared stdio connection for the live integration scripts. Dot-source after setting $Server.
param([ValidateSet('play','debug','sandbox')][string]$LiveProfile = 'sandbox')
function Start-OniTestClient {
    $start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Server).Path, "--live --no-watch --profile $LiveProfile")
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    [Diagnostics.Process]::Start($start)
}
$client = Start-OniTestClient

$script:serial = 100

function Send-Packet([hashtable]$Packet) {
    $client.StandardInput.WriteLine((ConvertTo-Json -InputObject $Packet -Depth 12 -Compress))
}
function Send-Call($Id, [string]$Name, [hashtable]$Arguments) {
    Send-Packet @{jsonrpc='2.0';id=$Id;method='tools/call';params=@{name=$Name;arguments=$Arguments}}
}
function Receive-Packet {
    $line = $client.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(15)).GetAwaiter().GetResult()
    if (!$line) { throw 'MCP terminated early.' }
    $script:replyBytes = [Text.Encoding]::UTF8.GetByteCount($line)
    $packet = $line | ConvertFrom-Json -Depth 40
    if ($packet.error) { throw $packet.error.message }
    return $packet
}
function Read-Payload($Packet) {
    if ($Packet.result.isError) { throw $Packet.result.content[0].text }
    return ($Packet.result.content[0].text | ConvertFrom-Json -Depth 40).result
}
function Invoke-Serial([string]$Name, [hashtable]$Arguments = @{}) {
    $script:serial++
    Send-Call $script:serial $Name $Arguments
    $packet = Receive-Packet
    if ($packet.id -is [string] -or $packet.id -ne $script:serial) { throw "Unexpected response to $Name ($($packet.id))." }
    Read-Payload $packet
}
function Initialize-Client {
    Send-Packet @{jsonrpc='2.0';id=1;method='initialize';params=@{protocolVersion='2025-11-25';capabilities=@{};clientInfo=@{name='OniStudio-tests';version='1'}}}
    if ((Receive-Packet).result.serverInfo.name -cne 'oni-studio') { throw 'Handshake failed.' }
    Send-Packet @{jsonrpc='2.0';method='notifications/initialized'}
}
function Close-Client {
    $client.StandardInput.Close()
    $null = $client.WaitForExit(3000)
    $client.Dispose()
}
