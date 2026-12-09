# Starts Jarvis on your computer: the API and the web app, hidden (no windows pile up). Logs: run-local.log (API) and run-local-web.log (web) in the API repo.
# Stop them with scripts\stop-local.ps1. Add -Visible to watch them in their own windows.
#   powershell -ExecutionPolicy Bypass -File scripts\run-local.ps1
# Keys: put them in a file named .env in the API repo (it is ignored by git), one per line, for example
#   GROQ_API_KEY=your-key
# This script loads that file into the API window only. It never prints a value and never writes one anywhere.
# Optional parameters: -Workspace "C:\jarvis-workspace"  -ApiPort 5080  -WebPort 5173  -WebRepo "C:\path\to\jarvisv2.0webapp"
param(
    [string]$Workspace = (Join-Path $env:USERPROFILE "jarvis-workspace"),
    [int]$ApiPort = 5080,
    [int]$WebPort = 5173,
    [string]$WebRepo = "",
    [string]$EnvFile = "",
    [string]$DataDir = "",
    [switch]$Visible
)

$ErrorActionPreference = "Stop"
$apiRepo = Split-Path -Parent $PSScriptRoot
if (-not $WebRepo) { $WebRepo = Join-Path (Split-Path -Parent $apiRepo) "jarvisv2.0webapp" }
if (-not (Test-Path (Join-Path $WebRepo "package.json"))) { throw "Web repo not found at $WebRepo. Pass -WebRepo." }

# Kept between starts (ignored by git): finished runs, what Jarvis remembers, saved builds, and which files Jarvis wrote itself.
if (-not $DataDir) { $DataDir = Join-Path $apiRepo ".local-data" }
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
New-Item -ItemType Directory -Force -Path $Workspace | Out-Null
$readme = Join-Path $Workspace "README.md"
if (-not (Test-Path $readme)) { "# Jarvis workspace`nPut files here for Jarvis to read.`n" | Set-Content -Encoding utf8 $readme }

# Names only are reported, never values.
$loaded = @()
$envFile = if ($EnvFile) { $EnvFile } else { Join-Path $apiRepo ".env" }
$loadLines = ""
if (Test-Path $envFile) {
    foreach ($line in Get-Content $envFile) {
        if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$') { $loaded += $matches[1] }
    }
    $loadLines = "Get-Content '$envFile' | ForEach-Object { if (`$_ -match '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$') { [Environment]::SetEnvironmentVariable(`$matches[1], `$matches[2].Trim().Trim('""'), 'Process') } }; "
}

$origin = "http://localhost:$WebPort"
$apiCmd = "$loadLines`$env:Jarvis__WorkspaceRoot='$Workspace'; `$env:Jarvis__DataDir='$DataDir'; `$env:Jarvis__AllowedOrigins='$origin'; Set-Location '$apiRepo'; dotnet run --project src/Jarvis.Api --urls http://localhost:$ApiPort 2>&1 | Tee-Object -FilePath '$apiRepo\run-local.log'"
$webLog = Join-Path $apiRepo "run-local-web.log"
$webCmd = "`$env:VITE_API_URL='http://localhost:$ApiPort'; Set-Location '$WebRepo'; npx vite --port $WebPort --strictPort --bypass-lock *> '$webLog'"

# -EncodedCommand carries the command as Base64, so quotes and spaces in it can never be split or lost on the way (a plain -Command string was).
function Start-Window([string]$command) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    if ($Visible) { Start-Process powershell -ArgumentList "-NoExit", "-EncodedCommand", $encoded }
    else { Start-Process powershell -WindowStyle Hidden -ArgumentList "-NoProfile", "-EncodedCommand", $encoded }
}

# One copy at a time: anything already listening on these two ports is an old Jarvis of ours; stop it first.
foreach ($port in $ApiPort, $WebPort) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | ForEach-Object {
        $p = Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue
        if ($p) { Stop-Process -Id $p.Id -Force }
    }
}
Start-Sleep -Seconds 1
Start-Window $apiCmd
Start-Window $webCmd

Write-Host "Jarvis is starting."
Write-Host "  Web app : $origin"
Write-Host "  API     : http://localhost:$ApiPort"
Write-Host "  Folder Jarvis may use: $Workspace"
if ($loaded.Count -gt 0) { Write-Host ("  Loaded from .env (names only): " + ($loaded -join ", ")) } else { Write-Host "  No .env in the API repo: the offline brain answers (list, read, search, write). Add GROQ_API_KEY to .env for a real model." }
