[CmdletBinding()]
param([string]$GameRoot = $env:ONI_INSTALL)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    & "$PSScriptRoot/build.ps1" -GameRoot $GameRoot
    $server = & "$PSScriptRoot/../OniStudio.Mcp/package.ps1"
    $version = Select-String -Path "$PSScriptRoot/mod_info.yaml" -Pattern '^version:\s*(\d+\.\d+\.\d+)\s*$'
    if (!$version) { throw 'Expected a semantic mod version.' }
    $tag = 'v' + $version.Matches[0].Groups[1].Value + '-preview'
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
    & ./tests/Test-OniPackages.ps1 -Server $server.FullName -Mod $mod -Bundle $bundle
    Get-FileHash -LiteralPath $mod,$server.FullName,$bundle -Algorithm SHA256 | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $(Split-Path -Leaf $_.Path)"
    } | Set-Content -Encoding utf8 "artifacts/OniStudioLive-$tag-SHA256SUMS.txt"
    Get-Content "artifacts/OniStudioLive-$tag-SHA256SUMS.txt"
} finally { Pop-Location }
