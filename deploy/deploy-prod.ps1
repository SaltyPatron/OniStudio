#Requires -Version 7
<#
.SYNOPSIS
    Deploys the Oni Studio static web hub (web/) to hart-prod:/opt/oni-studio/web,
    installs the loopback-only nginx vhost (127.0.0.1:8085), wires the existing
    hart-prod Cloudflare Tunnel ingress and proxied DNS CNAME via `cf`, and verifies
    HTTP 200 live on https://oni.hartonomous.com.
    Leaves all Laplace services (:8080, :5187, :5189, :5192) completely untouched.
#>
[CmdletBinding()]
param(
    [switch]$SkipNginx,
    [switch]$SkipCloudflare,
    [string]$Hostname = "oni.hartonomous.com",
    [string]$Zone = "hartonomous.com",
    [string]$TunnelId = $env:ONI_CF_TUNNEL_ID,
    [string]$OriginService = "http://localhost:8085",
    [string]$JumpHost = $(if ($env:ONI_JUMP_HOST) { $env:ONI_JUMP_HOST } else { "hart-server" }),
    [string]$ProdTarget = $env:ONI_PROD_TARGET,
    [string]$ProdKeyOnJump = "~/.ssh/google_compute_engine"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ProdTarget)) {
    throw "Set -ProdTarget or `$env:ONI_PROD_TARGET (e.g. user@tailscale-host)."
}

if (-not $SkipCloudflare -and [string]::IsNullOrWhiteSpace($TunnelId)) {
    throw "Set -TunnelId or `$env:ONI_CF_TUNNEL_ID (or pass -SkipCloudflare)."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$webDir = Join-Path $repoRoot "web"
$nginxConf = Join-Path $PSScriptRoot "nginx-oni.conf"

if (-not (Test-Path (Join-Path $webDir "index.html"))) {
    throw "Missing $webDir\index.html"
}

Write-Host "[1/5] Staging static web hub on $JumpHost..." -ForegroundColor Cyan
$stageDir = "/tmp/oni-studio-deploy"
ssh $JumpHost "rm -rf $stageDir && mkdir -p $stageDir/web"
if ($LASTEXITCODE -ne 0) { throw "Failed to prepare staging directory on $JumpHost." }

scp -r "$webDir/*" "${JumpHost}:${stageDir}/web/"
if ($LASTEXITCODE -ne 0) { throw "Failed to copy web/ to $JumpHost." }

if (-not $SkipNginx) {
    scp $nginxConf "${JumpHost}:${stageDir}/nginx-oni.conf"
    if ($LASTEXITCODE -ne 0) { throw "Failed to copy nginx-oni.conf to $JumpHost." }
}

Write-Host "[2/5] Syncing web hub from $JumpHost -> hart-prod:/opt/oni-studio/web..." -ForegroundColor Cyan
$syncCmd = "set -euo pipefail; " +
    "ssh -i $ProdKeyOnJump $ProdTarget 'sudo mkdir -p /opt/oni-studio/web && sudo chown -R `$(whoami) /opt/oni-studio/web'; " +
    "scp -i $ProdKeyOnJump -r $stageDir/web/* ${ProdTarget}:/opt/oni-studio/web/; " +
    "ssh -i $ProdKeyOnJump $ProdTarget 'sudo chown -R www-data:www-data /opt/oni-studio/web && sudo chmod -R a+rX /opt/oni-studio/web'"
ssh $JumpHost $syncCmd
if ($LASTEXITCODE -ne 0) { throw "Failed to sync web hub to hart-prod." }

if (-not $SkipNginx) {
    Write-Host "[3/5] Installing loopback nginx vhost (127.0.0.1:8085) on hart-prod..." -ForegroundColor Cyan
    $nginxCmd = "set -euo pipefail; " +
        "scp -i $ProdKeyOnJump $stageDir/nginx-oni.conf ${ProdTarget}:/tmp/oni.hartonomous.com.conf; " +
        "ssh -i $ProdKeyOnJump $ProdTarget 'sudo mv /tmp/oni.hartonomous.com.conf /etc/nginx/sites-available/oni.hartonomous.com && " +
        "sudo ln -sf /etc/nginx/sites-available/oni.hartonomous.com /etc/nginx/sites-enabled/oni.hartonomous.com && " +
        "sudo nginx -t && sudo systemctl reload nginx && curl -fsS -o /dev/null -w `"LOCAL_ORIGIN_HTTP=%{http_code}\n`" http://127.0.0.1:8085/'"
    ssh $JumpHost $nginxCmd
    if ($LASTEXITCODE -ne 0) { throw "Failed to install/verify nginx on hart-prod." }
}

ssh $JumpHost "rm -rf $stageDir" | Out-Null

if (-not $SkipCloudflare) {
    Write-Host "[4/5] Wiring Cloudflare Tunnel ingress + proxied DNS CNAME ($Hostname)..." -ForegroundColor Cyan
    $tunnelRaw = & cf tunnels config get $TunnelId -q
    if ($LASTEXITCODE -ne 0) { throw "Failed to read Cloudflare tunnel config for $TunnelId." }
    $tunnel = $tunnelRaw | ConvertFrom-Json -Depth 20

    $existingIngress = @($tunnel.config.ingress)
    $hasRule = $existingIngress | Where-Object { $_.PSObject.Properties['hostname'] -and $_.hostname -eq $Hostname -and $_.service -eq $OriginService }
    if (-not $hasRule) {
        $nonCatchAll = @($existingIngress | Where-Object { $_.PSObject.Properties['hostname'] -and $_.hostname -ne $Hostname })
        $catchAll = @($existingIngress | Where-Object { -not $_.PSObject.Properties['hostname'] })
        if ($catchAll.Count -eq 0) {
            $catchAll = @([ordered]@{ service = "http_status:404" })
        }

        $newIngress = @()
        $newIngress += $nonCatchAll
        $newIngress += [ordered]@{ hostname = $Hostname; service = $OriginService }
        $newIngress += $catchAll

        $payload = [ordered]@{
            config = [ordered]@{
                ingress = $newIngress
                'warp-routing' = $tunnel.config.'warp-routing'
            }
        } | ConvertTo-Json -Depth 20 -Compress

        $tmpJson = Join-Path ([System.IO.Path]::GetTempPath()) "cf_tunnel_oni.json"
        try {
            Set-Content -LiteralPath $tmpJson -Value $payload -Encoding UTF8 -NoNewline
            & cf tunnels config update $TunnelId --body $payload -q | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Failed to update Cloudflare tunnel ingress." }
        }
        finally {
            if (Test-Path $tmpJson) { Remove-Item $tmpJson -Force }
        }
        Write-Host "  Added tunnel ingress: $Hostname -> $OriginService" -ForegroundColor Green
    }
    else {
        Write-Host "  Tunnel ingress already present: $Hostname -> $OriginService" -ForegroundColor DarkGray
    }

    $records = (& cf dns records list -z $Zone -q | ConvertFrom-Json)
    $targetCname = "$TunnelId.cfargotunnel.com"
    $existingDns = @($records | Where-Object { $_.name -eq $Hostname })
    if ($existingDns.Count -eq 0) {
        $dnsBody = @{
            type    = "CNAME"
            name    = $Hostname
            content = $targetCname
            ttl     = 1
            proxied = $true
            comment = "Oni Studio static web hub via hart-prod tunnel"
        } | ConvertTo-Json -Compress
        & cf dns records create -z $Zone --body $dnsBody -q | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Failed to create Cloudflare DNS CNAME for $Hostname." }
        Write-Host "  Created proxied CNAME: $Hostname -> $targetCname" -ForegroundColor Green
    }
    else {
        Write-Host "  DNS record already exists: $Hostname -> $($existingDns[0].content) (proxied=$($existingDns[0].proxied))" -ForegroundColor DarkGray
    }
}

Write-Host "[5/5] Verifying live HTTPS endpoint https://$Hostname ..." -ForegroundColor Cyan
$ok = $false
for ($attempt = 1; $attempt -le 6; $attempt++) {
    try {
        $resp = Invoke-WebRequest -Uri "https://$Hostname/" -UseBasicParsing -TimeoutSec 15
        if ($resp.StatusCode -eq 200) {
            Write-Host "LIVE VERIFIED: https://$Hostname/ returned HTTP 200 ($($resp.RawContentLength) bytes)" -ForegroundColor Green
            $ok = $true
            break
        }
    }
    catch {
        if ($attempt -lt 6) {
            Start-Sleep -Seconds 3
        }
        else {
            throw "Public verification failed for https://$Hostname/: $($_.Exception.Message)"
        }
    }
}

if (-not $ok) {
    throw "https://$Hostname/ did not return HTTP 200."
}
