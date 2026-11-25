# Builds DamageTracker and makes a zip for r2modman "Import local mod".
# Author: Turtle-12
# The window stays open at the end and the full output is saved to build-log.txt.

param([switch]$NoPause)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$log = Join-Path $PSScriptRoot "build-log.txt"
Start-Transcript -Path $log -Force | Out-Null

try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "dotnet was not found. Install the .NET SDK (6 or newer), then open a new window and try again."
    }
    Write-Host "dotnet version: $(dotnet --version)"

    dotnet build -c Release -p:CopyToProfile=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed. Scroll up or open build-log.txt to see the error lines." }

    $dll = Join-Path $PSScriptRoot "bin\Release\net6.0\DamageTracker.dll"
    if (-not (Test-Path $dll)) { throw "Build reported success but $dll was not found." }

    $pkg = Join-Path $PSScriptRoot "package"
    if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
    New-Item -ItemType Directory $pkg | Out-Null

    Copy-Item manifest.json, icon.png, README.md $pkg
    Copy-Item $dll $pkg
    Copy-Item fonts (Join-Path $pkg "fonts") -Recurse

    $zip = Join-Path $PSScriptRoot "Turtle-12-DamageTracker-0.3.1.zip"
    Compress-Archive -Path "$pkg\*" -DestinationPath $zip -Force
    Write-Host ""
    Write-Host "SUCCESS: created $zip" -ForegroundColor Green
}
catch {
    Write-Host ""
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    Stop-Transcript | Out-Null
    Write-Host ""
    Write-Host "Full output saved to $log"
    if (-not $NoPause) { Read-Host "Press Enter to close" }
}
