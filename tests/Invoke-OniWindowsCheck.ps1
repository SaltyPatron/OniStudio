#requires -Version 7.4
# Run from a reviewed local checkout. Never poll for PRs or execute an arbitrary remote ref.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$Commit,
    [string[]]$WorkbenchSave = @(),
    [switch]$ReportToGitHub
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows) { throw 'The editor check requires Windows x64.' }
$source = (Resolve-Path "$PSScriptRoot/..").Path
$repository = 'SaltyPatron/OniStudio'
$context = 'oni-studio/windows-local'

function Send-OniCheckStatus([string]$State, [string]$Description) {
    if (!$ReportToGitHub) { return }
    gh api --method POST "repos/$repository/statuses/$Commit" -f "context=$context" -f "state=$State" -f "description=$Description" --silent
    if ($LASTEXITCODE) { throw "Unable to report $State to GitHub." }
}

if ((git -C $source rev-parse HEAD) -cne $Commit -or (git -C $source status --porcelain)) {
    throw 'Review and commit the working tree first. Specify its exact HEAD.'
}
$paths = @($WorkbenchSave | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
if ($ReportToGitHub -and (gh api "repos/$repository/commits/$Commit" --jq '.sha') -cne $Commit) {
    throw "The selected commit is unavailable on $repository."
}

$run = (New-Item -ItemType Directory -Path "$source/artifacts/check-$([guid]::NewGuid().ToString('N').Substring(0,12))").FullName
$checkout = Join-Path $run 'source'
Send-OniCheckStatus pending 'Running local Windows build, tests and package checks'
try {
    git clone --local --no-hardlinks --no-checkout --quiet $source $checkout
    git -C $checkout checkout --quiet --detach $Commit
    if ((git -C $checkout rev-parse HEAD) -cne $Commit -or (git -C $checkout status --porcelain)) {
        throw 'The isolated checkout differs from the requested revision.'
    }

    Push-Location $checkout
    try {
        $sdk = dotnet --version
        Write-Host "Testing $Commit using .NET SDK $sdk"
        dotnet restore OniStudio.slnx
        dotnet build OniStudio.slnx -c Release --no-restore -warnaserror
        dotnet test tests/OniSave.Tests -c Release --no-build --results-directory $run --logger 'trx;LogFileName=tests.trx'
        $counts = ([xml](Get-Content -Raw -LiteralPath "$run/tests.trx")).TestRun.ResultSummary.Counters
        $passed = [int]$counts.passed
        $skipped = [int]$counts.total - [int]$counts.executed
        if ($passed -lt 1 -or [int]$counts.failed -or $passed -ne [int]$counts.executed -or $skipped -lt 0) {
            throw 'No passing tests or incomplete test results.'
        }

        $editor = & ./src/OniStudio/package.ps1
        $server = & ./src/OniStudio.Mcp/package.ps1
        & ./tests/Test-OniPackages.ps1 -Editor $editor.Zip -EditorChecksums $editor.Checksums -Server $server.FullName
        foreach ($path in $paths) {
            pwsh -NoProfile -STA -File tests/Test-OniWorkbench.ps1 -Path $path
        }
        if (git status --porcelain) { throw 'The build changed tracked files or left unignored files.' }
    } finally {
        Pop-Location
    }
} catch {
    Send-OniCheckStatus failure 'Local Windows verification failed. Inspect the private build output.'
    throw
}
$description = "$passed passed, $skipped skipped. Editor and MCP archives verified. $($paths.Count) WPF walkthroughs passed."
Send-OniCheckStatus success $description
[pscustomobject]@{
    Commit = $Commit
    SDK = $sdk
    Checks = $description
    Checkout = $checkout
    Editor = $editor.Zip
    Checksums = $editor.Checksums
    Server = $server.FullName
}
