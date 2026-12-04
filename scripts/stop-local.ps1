# Stops the local Jarvis API and web app started by run-local.ps1.
param([int]$ApiPort = 5080, [int]$WebPort = 5173)
foreach ($port in $ApiPort, $WebPort) {
    Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | ForEach-Object {
        $p = Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue
        if ($p) { Write-Host "stopping $($p.ProcessName) on port $port"; Stop-Process -Id $p.Id -Force }
    }
}
