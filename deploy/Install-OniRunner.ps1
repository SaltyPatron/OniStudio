#requires -Version 7.4
# Run once from an elevated PowerShell on the dedicated build machine.
[CmdletBinding()]
param([switch]$CheckOnly)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Use 64-bit PowerShell on Windows x64.'
}
if (!$CheckOnly -and !([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this installer from an elevated PowerShell. Use -CheckOnly for an unprivileged preflight.'
}

$repository = 'SaltyPatron/OniStudio'
$api = "repos/$repository"
$runnerName = "oni-studio-$env:COMPUTERNAME"
$root = Join-Path $env:ProgramFiles 'OniStudioRunner'
$policy = "$api/actions/permissions/fork-pr-contributor-approval"
$requiredLabels = 'self-hosted','Windows','X64','oni-studio'

# The service uses the machine PATH, independent of the installer's user profile.
$machinePath = [Environment]::GetEnvironmentVariable('Path','Machine')
$tools = @{}
foreach ($tool in 'pwsh','git','gh') {
    foreach ($dir in $machinePath.Split(';', [StringSplitOptions]::RemoveEmptyEntries)) {
        $path = Join-Path $dir.Trim('"') "$tool.exe"
        if (Test-Path -LiteralPath $path -PathType Leaf) { $tools[$tool] = $path; break }
    }
    if (!$tools[$tool]) { throw "Install $tool on the machine PATH for the runner service." }
}
if ([version](& $tools.pwsh -NoProfile -NonInteractive -Command '$PSVersionTable.PSVersion.ToString()') -lt [version]'7.4') {
    throw 'The machine PATH requires PowerShell 7.4 or later.'
}
& $tools.git --version

function Invoke-OniGitHub([string[]]$Arguments) {
    & $tools.gh api --hostname github.com @Arguments
    if ($LASTEXITCODE) { throw 'GitHub API request failed. Check gh auth status and repository admin access.' }
}

function Get-OniRunner {
    $result = Invoke-OniGitHub @("$api/actions/runners?name=$runnerName")
    ($result | ConvertFrom-Json).runners | Where-Object name -EQ $runnerName
}

if ((Invoke-OniGitHub @($api,'--jq','.permissions.admin')) -ne 'true') {
    throw "Authenticate gh with admin access to $repository."
}
$approval = (Invoke-OniGitHub @($policy,'--jq','.approval_policy'))
$remote = Get-OniRunner
$existing = Test-Path -LiteralPath $root
if ($existing) {
    if (!(Test-Path -LiteralPath "$root/.runner") -or !(Test-Path -LiteralPath "$root/.service")) {
        throw "Existing directory $root is not a configured runner service. Inspect it before retrying."
    }
    $settings = Get-Content -Raw -LiteralPath "$root/.runner" | ConvertFrom-Json
    if (!$remote -or $settings.agentId -ne $remote.id -or $settings.agentName -ne $runnerName -or
        $settings.gitHubUrl.TrimEnd('/') -ne "https://github.com/$repository") {
        throw "The local runner does not match GitHub. Refusing to replace $root."
    }
} elseif ($remote) {
    throw "GitHub already has a runner named $runnerName. Refusing to replace it."
} else {
    $downloads = Invoke-OniGitHub @("$api/actions/runners/downloads") | ConvertFrom-Json
    $package = @($downloads | Where-Object { $_.os -eq 'win' -and $_.architecture -eq 'x64' })
    if ($package.Count -ne 1 -or $package[0].sha256_checksum -cnotmatch '^[a-fA-F0-9]{64}$' -or
        $package[0].download_url -cnotmatch '^https://github\.com/actions/runner/releases/download/v(\d+\.\d+\.\d+)/actions-runner-win-x64-\1\.zip$') {
        throw 'Missing or unexpected official Windows x64 runner archive or SHA-256.'
    }
    $package = $package[0]
    Write-Host "GitHub selected $($package.filename) for $repository."
}

Write-Host "Runner $runnerName in $root. External fork approval policy is $approval."
if ($CheckOnly) {
    if ($approval -ne 'all_external_contributors') {
        Write-Host 'Installation will require maintainer approval for all external fork workflows.'
    }
    if ($existing) { Write-Host "GitHub reports $($remote.status)." }
    return
}

if (!$existing) {
    $zip = Join-Path $env:TEMP "oni-runner-$([guid]::NewGuid().ToString('N')).zip"
    try {
        Invoke-WebRequest -Uri $package.download_url -OutFile $zip -ProgressAction SilentlyContinue
        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $package.sha256_checksum) {
            throw 'Runner archive SHA-256 mismatch.'
        }
        # The service installer grants its logon account access. Do not also
        # expose the registration files and workspace to every local user.
        $directory = New-Item -ItemType Directory -Path $root
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)
        foreach ($sid in 'S-1-5-18','S-1-5-32-544') {
            $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
                [Security.Principal.SecurityIdentifier]::new($sid), 'FullControl',
                'ContainerInherit,ObjectInherit', 'None', 'Allow'))
        }
        Set-Acl -LiteralPath $directory.FullName -AclObject $acl
        [IO.Compression.ZipFile]::ExtractToDirectory($zip, $root)
    } finally {
        if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    }
}

# This is a public repository. Labels alone cannot keep fork workflows off a runner.
if ($approval -ne 'all_external_contributors') {
    Write-Host 'Requiring approval for workflows from all external fork contributors.'
    Invoke-OniGitHub @($policy,'--method','PUT','-f','approval_policy=all_external_contributors','--silent')
    if ((Invoke-OniGitHub @($policy,'--jq','.approval_policy')) -ne 'all_external_contributors') {
        throw 'Unable to verify the fork approval policy.'
    }
}

if (!$existing) {
    # Use the official listener's service installer and its default Network Service identity.
    # Pass the short-lived registration token only to the child process.
    $start = [Diagnostics.ProcessStartInfo]::new("$root\bin\Runner.Listener.exe")
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    foreach ($key in @($start.Environment.Keys)) {
        if ($key -match '^(ACTIONS_RUNNER_INPUT_|GH_|GITHUB_)') { $null = $start.Environment.Remove($key) }
    }
    foreach ($arg in 'configure','--unattended','--url',"https://github.com/$repository",
        '--name',$runnerName,'--labels','oni-studio','--work','_work','--runasservice') {
        $start.ArgumentList.Add($arg)
    }
    $start.Environment['ACTIONS_RUNNER_INPUT_TOKEN'] = Invoke-OniGitHub @(
        "$api/actions/runners/registration-token",'--method','POST','--jq','.token')
    if (!$start.Environment['ACTIONS_RUNNER_INPUT_TOKEN']) { throw 'GitHub returned an empty registration token.' }
    try { $process = [Diagnostics.Process]::Start($start) }
    finally { $null = $start.Environment.Remove('ACTIONS_RUNNER_INPUT_TOKEN') }
    $process.WaitForExit()
    if ($process.ExitCode) { throw "Runner configuration failed. Inspect $root\_diag." }
}

$serviceName = (Get-Content -Raw -LiteralPath "$root/.service").Trim()
if ($serviceName -notmatch ('^actions\.runner\.[\w.-]+\.' + [regex]::Escape($runnerName) + '$')) {
    throw "Unexpected service name $serviceName."
}
$service = Get-Service -Name $serviceName
if ($service.StartType -ne 'Automatic') { throw "Expected automatic startup for $serviceName." }
if ($service.Status -eq 'Stopped') { Start-Service -Name $serviceName }
$service.WaitForStatus('Running',[TimeSpan]::FromSeconds(45))
$deadline = [DateTime]::UtcNow.AddMinutes(2)
do {
    $remote = Get-OniRunner
    if ($remote.status -eq 'online') {
        foreach ($label in $requiredLabels) {
            if ($label -notin $remote.labels.name) { throw "Missing runner label $label." }
        }
        Write-Host "$serviceName is running. GitHub confirms $runnerName is online with labels $($remote.labels.name -join ', ')."
        return
    }
    Start-Sleep -Seconds 3
} while ([DateTime]::UtcNow -lt $deadline)
throw "Windows reports $serviceName running but GitHub has not confirmed it online. Inspect $root\_diag."
