#requires -Version 7.2
# Package the standalone editor. This script has no GitHub or game dependency.
[CmdletBinding()]
param([string]$Tag)

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    $version = ([xml](Get-Content -Raw 'src/OniStudio/OniStudio.csproj')).Project.PropertyGroup.Version
    if ($version -cnotmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw 'Invalid editor project version.' }
    if (!$PSBoundParameters.ContainsKey('Tag')) { $Tag = "v$version" }
    if ($Tag -cne "v$version") { throw "Expected v$version for this checkout. Got '$Tag'." }
    $notes = "docs/releases/$Tag.md"
    if (!(Test-Path -LiteralPath $notes -PathType Leaf)) { throw "Missing release notes at $notes." }

    dotnet publish src/OniStudio/OniStudio.csproj -c Release -p:PublishProfile=win-x64-singlefile | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Editor publish failed.' }
    $exe = "src/OniStudio/bin/Release/net10.0-windows/publish/win-x64-singlefile/OniStudio.exe"
    $product = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
    if (($product -split '\+')[0] -cne $version) { throw "Unexpected executable version $product." }

    $out = "artifacts/editor/$Tag"
    $null = New-Item -ItemType Directory -Force -Path $out
    $zip = "$out/OniStudio-$Tag-win-x64-portable.zip"
    $hashes = "$out/SHA256SUMS.txt"
    # Keep the full manual usable outside the source checkout.
    $manual = (Get-Content -Raw -LiteralPath 'README.md') -replace '\]\(((?:docs|src|web)/[^)]+|LICENSE)\)', ('](https://github.com/SaltyPatron/OniStudio/blob/' + $Tag + '/$1)')
    Set-Content -LiteralPath "$out/README.md" -Value $manual -NoNewline -Encoding utf8
    Compress-Archive -LiteralPath $exe,'LICENSE',"$out/README.md" -DestinationPath $zip -Force
    Get-FileHash -LiteralPath $zip,$exe -Algorithm SHA256 | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $(Split-Path -Leaf $_.Path)"
    } | Set-Content -LiteralPath $hashes -Encoding utf8
    & ./tests/Test-OniPackages.ps1 -Editor $zip -EditorChecksums $hashes
    [pscustomobject]@{
        Tag = $Tag
        Zip = (Resolve-Path -LiteralPath $zip).Path
        Checksums = (Resolve-Path -LiteralPath $hashes).Path
        Notes = (Resolve-Path -LiteralPath $notes).Path
    }
} finally {
    Pop-Location
}
