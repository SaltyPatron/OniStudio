[CmdletBinding()]
param([string]$GameRoot = $env:ONI_INSTALL, [switch]$PassThru)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    & "$PSScriptRoot/build.ps1" -GameRoot $GameRoot | Out-Host
    $server = & "$PSScriptRoot/../OniStudio.Mcp/package.ps1"
    $version = Select-String -Path "$PSScriptRoot/mod_info.yaml" -Pattern '^version:\s*(\d+\.\d+\.\d+)\s*$'
    if (!$version) { throw 'Expected a semantic mod version.' }
    $tag = 'v' + $version.Matches[0].Groups[1].Value + '-preview'
    if ($server.Name -cne "OniStudioMcp-$tag.zip") { throw "Live $tag requires the matching MCP package." }
    $mod = "artifacts/OniStudioLive-$tag.zip"
    $bundle = "artifacts/OniStudioLiveTools-$tag.zip"
    $modFiles = 'OniStudioLive.dll', 'mod.yaml', 'mod_info.yaml'
    foreach ($file in $mod, $bundle) {
        $stream = [IO.File]::Create((Join-Path $PWD $file))
        try {
            $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
            try {
                function Add-PackageEntry([string]$path, [string]$name) {
                    $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Resolve-Path -LiteralPath $path).Path, $name)
                }
                foreach ($entry in $modFiles) { Add-PackageEntry "artifacts/OniStudioLive/$entry" "OniStudioLive/$entry" }
                if ($file -eq $bundle) {
                    Add-PackageEntry "$PSScriptRoot/install.ps1" 'install.ps1'
                    $source = [IO.Compression.ZipFile]::OpenRead($server.FullName)
                    try {
                        foreach ($entry in $source.Entries) {
                            $inputFile = $entry.Open()
                            $outputFile = $zip.CreateEntry($entry.FullName).Open()
                            try { $inputFile.CopyTo($outputFile) }
                            finally { $outputFile.Dispose(); $inputFile.Dispose() }
                        }
                    } finally { $source.Dispose() }
                }
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
    }
    $checksums = "artifacts/OniStudioLive-$tag-SHA256SUMS.txt"
    Get-FileHash -LiteralPath $mod,$server.FullName,$bundle -Algorithm SHA256 | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $(Split-Path -Leaf $_.Path)"
    } | Set-Content -Encoding utf8 -LiteralPath $checksums
    & ./tests/Test-OniPackages.ps1 -Server $server.FullName -Mod $mod -Bundle $bundle -LiveChecksums $checksums
    if ($PassThru) {
        [pscustomobject]@{
            Tag = "live-$tag"
            Mod = (Resolve-Path -LiteralPath $mod).Path
            Server = $server.FullName
            Bundle = (Resolve-Path -LiteralPath $bundle).Path
            Checksums = (Resolve-Path -LiteralPath $checksums).Path
        }
    } else { Get-Content -LiteralPath $checksums }
} finally { Pop-Location }
