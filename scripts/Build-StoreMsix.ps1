[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [string]$OutputPath = "",
    [switch]$Offline
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$projectPath = Join-Path $repoRoot "src\Aurequo.App\Aurequo.App.csproj"
$manifestPath = Join-Path $repoRoot "src\Aurequo.App\Package.appxmanifest"
$storeOutDir = Join-Path $repoRoot "artifacts\store"
New-Item -ItemType Directory -Force -Path $storeOutDir | Out-Null

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$manifestXml = Get-Content -Path $manifestPath -Raw
    $Version = [string]$manifestXml.Package.Identity.Version
}

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $storeOutDir "Aurequo_${Version}_x64_Store.msix"
} else {
    $OutputPath = [IO.Path]::GetFullPath($OutputPath)
}

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "Building Unsigned Microsoft Store MSIX" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$restoreArgs = @(
    "restore", $projectPath,
    "-p:Platform=x64",
    "-r", "win-x64",
    "-p:SelfContained=true",
    "-p:WindowsAppSDKSelfContained=true",
    "-p:WindowsPackageType=MSIX",
    "-p:TargetLatestRuntimePatch=false"
)
if ($Offline) {
    $localPackages = Join-Path $env:USERPROFILE ".nuget\packages"
    $restoreArgs += @("--source", $localPackages, "--ignore-failed-sources")
}

& dotnet @restoreArgs
if ($LASTEXITCODE -ne 0) {
    throw "MSIX restore failed (exit $LASTEXITCODE)."
}

& winapp package $projectPath `
    -c $Configuration `
    --arch x64 `
    --no-sign `
    --self-contained `
    --no-restore `
    -p "WindowsPackageType=MSIX" `
    -p "SelfContained=true" `
    -p "TargetLatestRuntimePatch=false" `
    -p "AppxPackageVersion=$Version" `
    --output $OutputPath
if ($LASTEXITCODE -ne 0) {
    throw "winapp package failed (exit $LASTEXITCODE)."
}

$inspectScript = Join-Path $repoRoot ".agents\skills\microsoft-store-publisher\scripts\inspect-msix.ps1"
if (Test-Path -LiteralPath $inspectScript) {
    & powershell -ExecutionPolicy Bypass -File $inspectScript `
        -PackagePath $OutputPath `
        -ExpectedIdentityName "Junn.Aurequo" `
        -ExpectedPublisher "CN=3AF17FDF-0D31-4168-AAC5-2854EE5E52F8" `
        -ExpectedDisplayName "Aurequo" `
        -ExpectedArchitecture "x64" `
        -RequireUnsigned
    if ($LASTEXITCODE -ne 0) {
        throw "inspect-msix.ps1 failed (exit $LASTEXITCODE)."
    }
}

$msixHash = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
$receipt = [ordered]@{
    packagePath = $OutputPath
    packageSha256 = $msixHash
    sizeBytes = (Get-Item -LiteralPath $OutputPath).Length
    identityName = "Junn.Aurequo"
    publisher = "CN=3AF17FDF-0D31-4168-AAC5-2854EE5E52F8"
    publisherDisplayName = "Junn"
    displayName = "Aurequo"
    version = $Version
    architecture = "x64"
    signed = $false
    createdAtUtc = [DateTime]::UtcNow.ToString("o")
}
$receiptPath = Join-Path $storeOutDir "package-receipt.json"
$receipt | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $receiptPath -Encoding UTF8
Write-Host "Receipt saved: $receiptPath" -ForegroundColor Green
