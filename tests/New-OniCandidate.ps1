#requires -Version 7.4
# Stage verified assets locally. No GitHub writes, game launch or real mod installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Save,
    [Parameter(Mandatory)][string]$PreviousMod,
    [string[]]$AdditionalWorkbenchSave = @(),
    [switch]$ReportToGitHub
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$Save = (Resolve-Path -LiteralPath $Save).Path
$previous = (Resolve-Path -LiteralPath $PreviousMod).Path
$commit = git -C $repo rev-parse HEAD
$results = & "$PSScriptRoot/Invoke-OniWindowsCheck.ps1" -Commit $commit -WorkbenchSave (@($Save) + $AdditionalWorkbenchSave) -ReportToGitHub:$ReportToGitHub
$check = $results[-1]
if ($check.Commit -cne $commit) { throw 'Missing clean Windows check result.' }
$run = Split-Path -Parent $check.Checkout
$root = Join-Path $run 'candidate'
Push-Location $check.Checkout
try {
    $live = & ./src/OniStudio.LiveMod/package.ps1 -PassThru
    $editorTag = Split-Path -Leaf (Split-Path -Parent $check.Editor)
    $notes = "docs/releases/$($live.Tag).md"
    $releaseNotes = Get-Content -Raw -LiteralPath $notes
    foreach ($file in $live.Mod,$live.Server,$live.Bundle,$live.Checksums) {
        if (!$releaseNotes.Contains((Split-Path -Leaf $file))) { throw "Update $notes for this package." }
    }
    $assets = [ordered]@{
        editor = @($check.Editor,$check.Checksums)
        companions = @($live.Server,$live.Mod,$live.Bundle,$live.Checksums)
        web = @('web/index.html','web/styles.css','web/player.html')
    }
    $files = foreach ($group in $assets.Keys) {
        $dir = New-Item -ItemType Directory -Path "$root/$group"
        foreach ($src in $assets[$group]) {
            $file = Copy-Item -LiteralPath $src -Destination $dir.FullName -PassThru
            $sha = (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
            if ($sha -ne (Get-FileHash -LiteralPath $src).Hash) { throw "Staging failed for $src." }
            [ordered]@{file="$group/$($file.Name)";sha256=$sha;bytes=$file.Length}
        }
    }
    $null = New-Item -ItemType Directory -Path "$root/notes"
    Copy-Item -LiteralPath "docs/releases/$editorTag.md",$notes -Destination "$root/notes"
    & ./tests/Test-OniPackages.ps1 -Editor $check.Editor -EditorChecksums $check.Checksums -Mod $live.Mod -Server $live.Server -Bundle $live.Bundle -LiveChecksums $live.Checksums
    & ./tests/Test-OniUpgrade.ps1 -PreviousMod $previous -Bundle $live.Bundle | Out-Host
    Expand-Archive -LiteralPath $check.Editor -DestinationPath "$run/editor"
    Expand-Archive -LiteralPath $live.Server -DestinationPath "$run/server"
    Expand-Archive -LiteralPath $live.Bundle -DestinationPath "$run/bundle"
    $exe = "$run/editor/OniStudio.exe"
    if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -cne "$($editorTag.Substring(1))+$commit") {
        throw 'The portable executable does not match the requested commit.'
    }
    $server = "$run/server/McpTool/OniStudio.Mcp.exe"
    $mcp = & ./tests/Test-OniPackagedMcp.ps1 -Server $server -Save $Save -RequireDisconnected
    $mcp | Format-List | Out-Host
    $edit = & ./tests/Test-OniPortableEditor.ps1 -Editor $exe -Save $Save
    if (!$edit.OriginalUnchanged -or !(Test-Path -LiteralPath $edit.Edited)) { throw 'Missing portable edit.' }
    & ./tests/Test-OniWorkshopUi.ps1 -Editor $exe | Out-Host
    if (git status --porcelain) { throw 'Checkout changed during verification.' }
    $manifest = [ordered]@{
        commit=$commit; sdk=$check.SDK; editorTag=$editorTag; companionTag=$live.Tag
        checks=$check.Checks; mcp=$mcp; editorAlarm=$edit.Alarm; files=$files
    }
    $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$root/candidate.json" -Encoding utf8
    [pscustomobject]@{
        Commit=$commit; Directory=$root; Checkout=$check.Checkout; Checks=$check.Checks
        Editor=$exe; EditedSave=$edit.Edited; Server=$server; LiveTools="$run/bundle"
    }
} finally { Pop-Location }
