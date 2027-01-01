param(
    [switch]$Rebuild,
    [switch]$Admin,
    [string]$Page = ""
)

$ErrorActionPreference = "Stop"

if (Test-Path "$env:USERPROFILE\.cargo\bin\cargo.exe") {
    $env:PATH = "$env:USERPROFILE\.cargo\bin;$env:PATH"
}

$exePath = Join-Path $PSScriptRoot "target\release\WinDiagPro.exe"

if ($Rebuild -or -not (Test-Path $exePath)) {
    Write-Host "Building WinDiagPro (Rust x64 Release Single EXE)..." -ForegroundColor Cyan
    Push-Location $PSScriptRoot
    try {
        cargo build --release
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    } finally {
        Pop-Location
    }
}

if (Test-Path $exePath) {
    Write-Host "Launching WinDiag Pro..." -ForegroundColor Green
    $argList = @()
    if (-not [string]::IsNullOrWhiteSpace($Page)) {
        $argList += "--page=$Page"
    }
    if ($Admin) {
        if ($argList.Count -gt 0) {
            Start-Process -FilePath $exePath -ArgumentList $argList -Verb RunAs
        } else {
            Start-Process -FilePath $exePath -Verb RunAs
        }
    } else {
        if ($argList.Count -gt 0) {
            Start-Process -FilePath $exePath -ArgumentList $argList
        } else {
            Start-Process -FilePath $exePath
        }
    }
} else {
    Write-Error "Build output not found at $exePath"
}
