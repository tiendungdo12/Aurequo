[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Version = "",
    [string]$OutputDir = "",
    [switch]$BuildInstaller,
    [switch]$Offline
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$projectPath = Join-Path $repoRoot "src\Aurequo.App\Aurequo.App.csproj"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$propsXml = Get-Content -LiteralPath (Join-Path $repoRoot "Directory.Build.props") -Encoding UTF8
    $Version = [string]$propsXml.Project.PropertyGroup.Version
}
$Version = $Version.Trim().TrimStart('v', 'V')
$coreVersion = ($Version -split '-')[0]
$parts = $coreVersion.Split('.')
while ($parts.Count -lt 4) { $parts += '0' }
$version4 = ($parts[0..3] -join '.')

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\github-release"
} else {
    $OutputDir = [IO.Path]::GetFullPath($OutputDir)
}

$publishDir = Join-Path $OutputDir "publish"
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "Building Unpackaged GitHub Release v$Version" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

$publishArgs = @(
    "publish", $projectPath,
    "-c", $Configuration,
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:Platform=x64",
    "-p:WindowsPackageType=None",
    "-p:WindowsAppSDKSelfContained=true",
    "-p:TargetLatestRuntimePatch=false",
    "-p:Version=$Version",
    "-p:AssemblyVersion=$version4",
    "-p:FileVersion=$version4",
    "-p:InformationalVersion=$Version",
    "-o", $publishDir,
    "--nologo"
)

if ($Offline) {
    $localPackages = Join-Path $env:USERPROFILE ".nuget\packages"
    $publishArgs += @("-p:RestoreSources=$localPackages", "--source", $localPackages)
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit $LASTEXITCODE)."
}

# Remove debug symbols and include repository notices cleanly in the standalone bundle.
Get-ChildItem -LiteralPath $publishDir -Recurse -Filter *.pdb | Remove-Item -Force
foreach ($docName in @("LICENSE", "PRIVACY.md", "SECURITY.md")) {
    $docPath = Join-Path $repoRoot $docName
    if (Test-Path -LiteralPath $docPath) {
        Copy-Item -LiteralPath $docPath -Destination (Join-Path $publishDir $docName) -Force
    }
}

$portableZip = Join-Path $OutputDir "Aurequo-v${Version}-win-x64-portable.zip"
if (Test-Path -LiteralPath $portableZip) {
    Remove-Item -LiteralPath $portableZip -Force
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $publishDir,
    $portableZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)
Write-Host "Portable ZIP created: $portableZip" -ForegroundColor Green

$producedFiles = [System.Collections.Generic.List[string]]::new()
$producedFiles.Add($portableZip)

if ($BuildInstaller) {
    $isccCandidates = @(
        (Get-Command "ISCC.exe" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path -LiteralPath $_) }

    $iscc = $isccCandidates | Select-Object -First 1
    if (-not $iscc) {
        throw "Inno Setup 6 (ISCC.exe) was not found. Install Inno Setup 6 or omit -BuildInstaller."
    }

    $issPath = Join-Path $repoRoot "packaging\inno\Aurequo.iss"
    $setupBaseName = "Aurequo-v${Version}-win-x64-setup"
    & $iscc `
        "/DMyAppVersion=$coreVersion" `
        "/DSourceDir=$publishDir" `
        "/DOutputDir=$OutputDir" `
        "/DOutputBaseFilename=$setupBaseName" `
        $issPath
    if ($LASTEXITCODE -ne 0) {
        throw "ISCC.exe failed (exit $LASTEXITCODE)."
    }

    $setupExe = Join-Path $OutputDir "$setupBaseName.exe"
    Write-Host "Installer EXE created: $setupExe" -ForegroundColor Green
    $producedFiles.Add($setupExe)
}

$checksumLines = foreach ($file in $producedFiles) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($file))"
}
$checksumPath = Join-Path $OutputDir "SHA256SUMS.txt"
$checksumLines | Set-Content -LiteralPath $checksumPath -Encoding UTF8
Write-Host "Checksums written: $checksumPath" -ForegroundColor Green
