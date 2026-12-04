# Stops the local Jarvis servers, rebuilds the API, starts both again (through run-local.ps1) and waits until the API answers.
# Used between rounds of the improvement loop. Parameters match run-local.ps1.
param(
    [string]$Workspace = "",
    [int]$ApiPort = 5081,
    [int]$WebPort = 5174,
    [string]$WebRepo = "",
    [string]$EnvFile = ""
)
$ErrorActionPreference = "Stop"
$apiRepo = Split-Path -Parent $PSScriptRoot

foreach ($port in $ApiPort, $WebPort) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | ForEach-Object {
        $p = Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue
        if ($p) { Stop-Process -Id $p.Id -Force }
    }
}
Start-Sleep -Seconds 2

$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Push-Location $apiRepo
try {
    $errors = dotnet build Jarvis.sln --nologo -v q 2>&1 | Select-String -Pattern " error "
    if ($errors) { $errors | Select-Object -First 5; throw "build failed" }
} finally { Pop-Location }

$args2 = @("-ApiPort", $ApiPort, "-WebPort", $WebPort)
if ($Workspace) { $args2 += @("-Workspace", $Workspace) }
if ($WebRepo) { $args2 += @("-WebRepo", $WebRepo) }
if ($EnvFile) { $args2 += @("-EnvFile", $EnvFile) }
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "run-local.ps1") @args2 | Select-Object -Last 1

for ($i = 0; $i -lt 60; $i++) {
    try { if ((Invoke-WebRequest -UseBasicParsing "http://localhost:$ApiPort/health" -TimeoutSec 2).StatusCode -eq 200) { Write-Host "API is up"; break } } catch { Start-Sleep -Seconds 2 }
}
Start-Sleep -Seconds 15 # the first model-list lookup and the web dev server need a moment
