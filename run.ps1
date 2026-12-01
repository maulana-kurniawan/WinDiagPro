param(
    [switch]$Rebuild,
    [switch]$Admin
)

$ErrorActionPreference = "Stop"
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source)
$localDotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
if (Test-Path $localDotnet) {
    $dotnet = $localDotnet
}

$exePath = Join-Path $PSScriptRoot "WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe"

if ($Rebuild -or -not (Test-Path $exePath)) {
    Write-Host "Building WinDiagPro (WinUI 3 x64 Release)..." -ForegroundColor Cyan
    & $dotnet build (Join-Path $PSScriptRoot "WinDiagPro\WinDiagPro.csproj") -c Release -p:Platform=x64
}

if (Test-Path $exePath) {
    Write-Host "Launching WinDiag Pro..." -ForegroundColor Green
    if ($Admin) {
        Start-Process -FilePath $exePath -Verb RunAs
    } else {
        Start-Process -FilePath $exePath
    }
} else {
    Write-Error "Build output not found at $exePath"
}
