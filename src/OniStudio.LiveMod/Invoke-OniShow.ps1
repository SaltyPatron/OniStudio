# PowerShell 7. The live mod owns timing and resolves all resources in ONI.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][int]$X,
    [Parameter(Mandatory)][int]$Y,
    [int]$Width = 10, [int]$Height = 6,
    [int[]]$CastIds,
    [int[]]$Waves = @(1, 1, 2, 4, 4, 8, 8, 12, 12, 12),
    [int]$Seed = 457140,
    [ValidateRange(0,2147483647)][int]$IntroMs = 1650,
    [ValidateRange(0,2147483647)][int]$PanMs = 3100,
    [string]$Face = 'MEEP', [string]$Hair = 'NIKOLA',
    [string[]]$Outfit = @('ShoesBasicWhite','PantsVelourBlue','GlovesLongWhite','TopRaglanCobalt'),
    [hashtable]$Upgrades = @{level=64; invincible=$true; thermal=$true; breath=$true; lifeSupport=$false},
    [hashtable[]]$Finale = @(@{action='drop';prefab='FieldRation';count=5;units=20},
        @{action='creature';prefab='Hatch';count=3}),
    [switch]$Excavate, [switch]$Play
)
$ErrorActionPreference = 'Stop'
$client = Join-Path $PSScriptRoot 'Invoke-OniTool.ps1'
if (!(Test-Path -LiteralPath $client)) { $client = Join-Path $PSScriptRoot '../OniStudio.Mcp/Invoke-OniTool.ps1' }
function Invoke-ShowCommand([string]$Tool, [hashtable]$Parameters=@{}) {
    (& $client -Name $Tool -Arguments $Parameters).result
}
$roster = @(Invoke-ShowCommand 'cast')
if (!$PSBoundParameters.ContainsKey('CastIds')) { $CastIds = @($roster | Select-Object -First 3 -ExpandProperty id) }
if (!$CastIds.Count -or ($CastIds | Sort-Object -Unique).Count -ne $CastIds.Count) { throw 'Choose distinct starter IDs.' }
$star = $roster | Where-Object id -eq $CastIds[0]
if (!$star) { throw 'No such lead duplicant on the active asteroid.' }
$style = @{face=$Face;hair=$Hair;outfit=$Outfit} + $Upgrades
$area = @{x=$X;y=$Y;width=$Width;height=$Height}
$panAt = $IntroMs + 3500
$revealAt = $panAt + $PanMs + 500
$cues = @(
    @{atMs=0;action='camera';x=$star.x;y=$star.y;size=5;durationMs=$IntroMs}
    (@{atMs=$IntroMs+700;action='transform';ids=@($CastIds[0])} + $style)
    if ($CastIds.Count -gt 1) {
        (@{atMs=$IntroMs+2400;action='transform';ids=@($CastIds | Select-Object -Skip 1)} + $style)
    }
    @{atMs=$panAt;action='camera';x=$X+[int][math]::Floor($Width/2);y=$Y+[int][math]::Floor($Height/2)-1;size=8;durationMs=$PanMs}
    if ($Excavate) { (@{atMs=$revealAt;action='excavate'} + $area) }
)
$at = $revealAt + 1300
foreach ($count in $Waves) {
    $cues += (@{atMs=$at;action='dupes';count=$count} + $area + $style)
    $at += [int][math]::Round(900 / [math]::Sqrt([math]::Max(1,$count)))
}
foreach ($item in $Finale) {
    $cues += (@{atMs=$at} + $area + $item)
    $at += 400
}
$plan = @{seed=$Seed;cues=$cues}
$preview = Invoke-ShowCommand 'preview_cues' $plan
if (!$Play) { return $preview }
$wasPaused = (Invoke-ShowCommand 'observe').paused
try {
    if ($wasPaused -and (Invoke-ShowCommand 'resume').paused) { throw 'Simulation stayed paused.' }
    $result = Invoke-ShowCommand 'play_cues' $plan
    while ($result.state -eq 'running') {
        Start-Sleep -Milliseconds 350
        $result = Invoke-ShowCommand 'cue_status'
    }
    if ($result.state -ne 'complete') { throw "Show $($result.state) $($result.error)" }
    $result
} finally {
    if ($wasPaused) { $null = Invoke-ShowCommand 'pause' }
}
