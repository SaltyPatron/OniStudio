#requires -Version 7.2
# Test System.IO.Directory.Delete using disposable files outside the game and Documents.
# No input paths. No OneDrive or ONI installation required.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This test exercises Windows directory deletion.' }
$parent = Get-Item -LiteralPath ([Environment]::GetFolderPath('LocalApplicationData')) -Force
if ($parent.LinkTarget) { throw 'LocalApplicationData is redirected through a link.' }
$testRoot = Join-Path $parent.FullName ('OniStudio-delete-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testRoot
try {
    foreach ($case in 'Normal','Archive','ReadOnlyChild','ReadOnlyParent') {
        $mod = Join-Path $testRoot $case
        $assets = Join-Path $mod 'assets'
        $null = [IO.Directory]::CreateDirectory($assets)
        [IO.File]::WriteAllText("$mod\manifest.txt", 'test')
        [IO.File]::WriteAllText("$assets\content.txt", 'test')
        $blocked = switch ($case) {
            'ReadOnlyChild' { $assets }
            'ReadOnlyParent' { $mod }
        }
        if ($blocked) {
            [IO.File]::SetAttributes($blocked, ([IO.File]::GetAttributes($blocked) -bor [IO.FileAttributes]::ReadOnly))
        } elseif ($case -eq 'Archive') {
            [IO.File]::SetAttributes($assets, ([IO.File]::GetAttributes($assets) -bor [IO.FileAttributes]::Archive))
        }
        # Validate all targets before recursive deletion. Refuse links or any unexpected entries.
        foreach ($dir in $testRoot,$mod,$assets) {
            $item = Get-Item -LiteralPath $dir -Force
            if ($item.FullName -cne $dir -or $item.LinkTarget -or !$item.PSIsContainer) {
                throw 'Unexpected test directory.'
            }
        }
        $allowed = @($assets, "$mod\manifest.txt", "$assets\content.txt")
        foreach ($item in Get-ChildItem -LiteralPath $mod -Force -Recurse) {
            if ($item.FullName -cnotin $allowed -or $item.LinkTarget) { throw 'Unexpected test entry.' }
        }
        $failure = $null
        try { [IO.Directory]::Delete($mod, $true) }
        catch { $failure = $_.Exception.GetBaseException() }
        $remaining = if (Test-Path -LiteralPath $mod) {
            @(Get-ChildItem -LiteralPath $mod -File -Force -Recurse).Count
        } else { 0 }
        $remained = [IO.Directory]::Exists($mod)
        if ($blocked) {
            if ($failure -isnot [IO.IOException] -or !$remained -or $remaining -or ![IO.Directory]::Exists($blocked)) {
                throw "Different deletion behavior in $case. Inspect the result before inferring a cause."
            }
            # Clear only the bit applied to the disposable test directory, then retry.
            [IO.File]::SetAttributes($blocked, ([IO.File]::GetAttributes($blocked) -band (-bnot [IO.FileAttributes]::ReadOnly)))
            if ($blocked -eq $assets) { [IO.Directory]::Delete($assets, $false) }
            [IO.Directory]::Delete($mod, $false)
        } elseif ($failure -or $remained) {
            throw "Control failed in $case. $failure"
        }
        [pscustomobject]@{
            Case = $case
            InitialError = if ($failure) { $failure.GetType().Name }
            FilesLeft = $remaining
            FolderLeft = $remained
            RemovedAfterClearing = if ($blocked) { ![IO.Directory]::Exists($mod) }
        }
    }
} finally {
    if (![IO.Directory]::GetFileSystemEntries($testRoot).Length) {
        [IO.Directory]::Delete($testRoot, $false)
    } else { Write-Warning "Test data retained at $testRoot" }
}
