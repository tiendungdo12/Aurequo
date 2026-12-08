[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "Building Aurequo in Release configuration" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$slnPath = "Aurequo.sln"
dotnet build $slnPath -c Release -p:Platform=x64 -m:1 --nologo
if ($LASTEXITCODE -ne 0) { throw "Release build failed (exit $LASTEXITCODE)." }

Write-Host "Shutting down MSBuild background servers..." -ForegroundColor Gray
dotnet build-server shutdown | Out-Null

$releaseExe = "src\Aurequo.App\bin\x64\Release\net11.0-windows10.0.22621.0\Aurequo.App.exe"
if (Test-Path $releaseExe) {
    $sizeMB = [Math]::Round((Get-Item $releaseExe).Length / 1MB, 2)
    Write-Host "Release Build Complete!" -ForegroundColor Green
    Write-Host "Binary: $releaseExe ($sizeMB MB)" -ForegroundColor Green
} else {
    Write-Error "Release executable not found at expected path: $releaseExe"
}
