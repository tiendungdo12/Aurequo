param(
    [switch]$NoBuild,
    [string]$Filter
)

$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../tests/Aurequo.App.Tests/Aurequo.App.Tests.csproj'))
$testExe = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../tests/Aurequo.App.Tests/bin/x64/Release/net11.0-windows10.0.22621.0/Aurequo.App.Tests.exe'))
$runId = [guid]::NewGuid().ToString('N')
$results = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../artifacts/ui-tests/$runId"))
$tempRoot = Join-Path ([IO.Path]::GetTempPath()) "Aurequo-UI-Tests-$runId"
$previousTempRoot = $env:AUREQUO_UI_TEST_TEMP_ROOT
$ownsTempRoot = $false

try {
    if (-not $NoBuild) {
        dotnet build $project -c Release -p:Platform=x64 -m:1 --nologo
        if ($LASTEXITCODE -ne 0) {
            throw 'UI test build failed.'
        }
    }

    if (-not (Test-Path $testExe)) {
        throw "UI test executable not found at '$testExe'."
    }

    New-Item -ItemType Directory -Path $results -Force | Out-Null
    New-Item -ItemType Directory -Path $tempRoot | Out-Null
    $ownsTempRoot = $true
    $env:AUREQUO_UI_TEST_TEMP_ROOT = $tempRoot

    $exeArgs = @('--report-trx', '--results-directory', $results)
    if (-not [string]::IsNullOrWhiteSpace($Filter)) {
        $effectiveFilter = $Filter.Trim()
        if ($effectiveFilter -notmatch '[=~!&|()]') {
            $needle = $effectiveFilter.Trim('*')
            if (-not [string]::IsNullOrWhiteSpace($needle)) {
                $effectiveFilter = "FullyQualifiedName~$needle"
            }
        }
        $exeArgs += @('--filter', $effectiveFilter)
    }

    & $testExe @exeArgs
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "MSTest UI failed (exit $exitCode)."
    }

    $trxFile = Get-ChildItem -Path $results -Filter '*.trx' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First 1

    if ($null -eq $trxFile) {
        throw "No .trx report found in '$results'."
    }

    [xml]$trx = Get-Content -Path $trxFile.FullName -Raw
    $outcome = $trx.TestRun.ResultSummary.outcome
    $counters = $trx.TestRun.ResultSummary.Counters
    $total = [int]$counters.total
    $executed = [int]$counters.executed
    $passed = [int]$counters.passed
    $failed = [int]$counters.failed
    $errorCount = [int]$counters.error
    $timeout = [int]$counters.timeout

    Write-Host "TRX Summary ($($trxFile.Name)): outcome=$outcome, total=$total, executed=$executed, passed=$passed, failed=$failed, error=$errorCount, timeout=$timeout"

    if ($outcome -ne 'Completed') {
        throw "TRX outcome was '$outcome' (expected 'Completed')."
    }
    if ($failed -gt 0 -or $errorCount -gt 0 -or $timeout -gt 0) {
        throw "TRX reported failures: failed=$failed, error=$errorCount, timeout=$timeout."
    }
    if (-not $Filter -and $passed -le 0) {
        throw "TRX reported 0 passed tests on unfiltered run."
    }
}
finally {
    if ($null -ne $previousTempRoot) {
        $env:AUREQUO_UI_TEST_TEMP_ROOT = $previousTempRoot
    }
    else {
        Remove-Item Env:\AUREQUO_UI_TEST_TEMP_ROOT -ErrorAction SilentlyContinue
    }

    if ($ownsTempRoot -and (Test-Path -LiteralPath $tempRoot -PathType Container)) {
        $fullTempRoot = [IO.Path]::GetFullPath($tempRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
        $expectedParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
        if ([IO.Path]::GetDirectoryName($fullTempRoot) -eq $expectedParent -and
            [IO.Path]::GetFileName($fullTempRoot).StartsWith('Aurequo-UI-Tests-', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $fullTempRoot -Recurse -Force
        }
    }
}
