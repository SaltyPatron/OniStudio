# A Windows runner can publish the server without a game installation.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '../..')
try {
    $version = ([xml](Get-Content -Raw "$PSScriptRoot/OniStudio.Mcp.csproj")).Project.PropertyGroup.Version
    if ($version -cnotmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw 'Expected an MCP package version.' }
    dotnet publish src/OniStudio.Mcp -c Release -o artifacts/McpTool -p:DebugType=None -p:NuGetAudit=false | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'MCP publish failed.' }
    $archive = Join-Path $PWD "artifacts/OniStudioMcp-v$version.zip"
    $serverFiles = 'OniSave.dll', 'OniStudio.Mcp.dll', 'OniStudio.Mcp.exe',
        'OniStudio.Mcp.deps.json', 'OniStudio.Mcp.runtimeconfig.json',
        'System.Security.Permissions.dll', 'System.Windows.Extensions.dll',
        'runtimes/win/lib/net8.0/System.Windows.Extensions.dll'
    $stream = [IO.File]::Create($archive)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            function Add-McpEntry([string]$path, [string]$name) {
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Resolve-Path -LiteralPath $path).Path, $name)
            }
            foreach ($file in $serverFiles) { Add-McpEntry "artifacts/McpTool/$file" "McpTool/$file" }
            foreach ($file in 'Invoke-OniTool.ps1','Measure-OniUsage.ps1') { Add-McpEntry "$PSScriptRoot/$file" $file }
            foreach ($file in 'Invoke-OniShow.ps1','Export-OniReplay.ps1','README.md') {
                Add-McpEntry "src/OniStudio.LiveMod/$file" $file
            }
            Add-McpEntry 'web/player.html' 'player.html'
            Add-McpEntry 'LICENSE' 'LICENSE'
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    Get-Item -LiteralPath $archive
} finally { Pop-Location }
