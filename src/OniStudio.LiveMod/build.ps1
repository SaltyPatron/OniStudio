[CmdletBinding(DefaultParameterSetName='Release')]
param(
    [string]$GameRoot = $env:ONI_INSTALL,
    [Parameter(ParameterSetName='Development')][switch]$Development,
    [Parameter(ParameterSetName='Update')][switch]$UpdateActions
)

$ErrorActionPreference = "Stop"
if (!$GameRoot) {
    $GameRoot = Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\OxygenNotIncluded'
}
$managed = Join-Path $GameRoot 'OxygenNotIncluded_Data\Managed'
$target = Join-Path $PSScriptRoot '..\..\artifacts\OniStudioLive'
if ($Development -or $UpdateActions) { $target = Join-Path $PSScriptRoot '..\..\artifacts\DevMod\OniStudioLive' }
New-Item -ItemType Directory -Path $target -Force | Out-Null
$sdk = Join-Path (Split-Path (Get-Command dotnet).Source) "sdk\$(dotnet --version)"
$references = @(
    'mscorlib','System','System.Core','netstandard','System.Runtime','System.Xml',
    'Assembly-CSharp','Assembly-CSharp-firstpass','Newtonsoft.Json','0Harmony',
    'UnityEngine','UnityEngine.CoreModule','UnityEngine.ScreenCaptureModule',
    'UnityEngine.ImageConversionModule','UnityEngine.InputLegacyModule',
    'UnityEngine.UI','UnityEngine.UIModule','UnityEngine.Physics2DModule',
    'Unity.TextMeshPro','UnityEngine.TextRenderingModule'
) | ForEach-Object { "-reference:$(Join-Path $managed "$_.dll")" }
$sources = @((Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName)
$sources += Join-Path $PSScriptRoot '..\OniSave\Studio\LivePowerTags.cs'
$effects = @((Get-ChildItem -LiteralPath "$PSScriptRoot/Effects" -Filter '*.cs').FullName)
$sources += $effects
$output = Join-Path $target 'OniStudioLive.dll'
if ($Development) { $sources += Join-Path $PSScriptRoot 'Development/Reload.cs' }
if ($UpdateActions) {
    $client = Join-Path $PSScriptRoot '../OniStudio.Mcp/Invoke-OniTool.ps1'
    $status = (& $client -Name session_status).result
    if (!$status.connected -or !$status.development) { throw 'Connect a development build of Oni Studio Live first.' }
    if (!$status.compatible) { throw 'The running mod and MCP server must match before hot reload. Install the matching host and restart ONI.' }
    $root = Join-Path $env:LOCALAPPDATA 'OniStudio/Live'
    $session = [guid]::ParseExact((Get-Content -Raw "$root/current"), 'N').ToString('N')
    $folder = Join-Path $root $session
    $references += "-reference:$output"
    $sources = @("$PSScriptRoot/Actions.cs", "$PSScriptRoot/EquipmentOrders.cs", "$PSScriptRoot/ScreenState.cs", "$PSScriptRoot/MoveOrders.cs")
    $sources += @("$PSScriptRoot/NewGameOrders.cs", "$PSScriptRoot/ColonyFiles.cs")
    $sources += $effects
    $version = 'OniStudioActions_' + [guid]::NewGuid().ToString('N')
    $output = Join-Path $folder "$version.dll"
}
# Keep the live inventory with the dispatch assembly, including hot updates.
$actionSource = Get-Content -LiteralPath "$PSScriptRoot/Actions.cs" -Raw
$commands = @([regex]::Matches($actionSource, 'case\s+"([a-z_]+)"\s*:|\bname == "([a-z_]+)"') |
    ForEach-Object { $_.Groups[1].Value + $_.Groups[2].Value } | Sort-Object -Unique)
if ('observe' -notin $commands -or 'pause' -notin $commands) { throw 'Missing live dispatch declarations.' }
$versionLine = Select-String -LiteralPath "$PSScriptRoot/mod_info.yaml" -Pattern '^version:\s*(\d+\.\d+\.\d+)\s*$'
if (!$versionLine) { throw 'Missing mod version.' }
$generated = Join-Path (Split-Path $target -Parent) ("Dispatch-" + [guid]::NewGuid().ToString('N') + ".cs")
try {
    $source = 'namespace OniStudio.Live { internal static class DispatchInfo { internal const string Version = "' +
        $versionLine.Matches[0].Groups[1].Value + '"; internal const string Commands = "' + ($commands -join ' ') + '"; } }'
    [IO.File]::WriteAllText($generated, $source)
    dotnet (Join-Path $sdk 'Roslyn\bincore\csc.dll') -noconfig -nostdlib -nologo -target:library -warnaserror -optimize+ -deterministic+ "-out:$output" @references @sources $generated
    if ($LASTEXITCODE -ne 0) { throw "Build failed. Check the ONI installation and game build." }
} finally { [IO.File]::Delete($generated) }
if ($UpdateActions) {
    if ((Get-Content -Raw "$root/current") -cne $session) { throw 'ONI session changed while building.' }
    [IO.File]::Move($output, (Join-Path $folder 'next-actions.dll'))
    $result = (& $client -Name session_status).result
    if ($result.actions -cne $version) { throw 'ONI did not acknowledge this action build.' }
    "Active actions $version"
    return
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'mod.yaml'),(Join-Path $PSScriptRoot 'mod_info.yaml') -Destination $target
Get-ChildItem -LiteralPath $target | Select-Object Name,Length
