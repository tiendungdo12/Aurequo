param(
    [switch]$NoBuild,
    [ValidateRange(1, 600)]
    [int]$IdleSeconds = 30
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$appProject = Join-Path $repoRoot 'src/Aurequo.App/Aurequo.App.csproj'
$testProject = Join-Path $repoRoot 'tests/Aurequo.App.Tests/Aurequo.App.Tests.csproj'
$appExe = Join-Path $repoRoot 'src/Aurequo.App/bin/x64/Release/net11.0-windows10.0.22621.0/Aurequo.App.exe'
$testExe = Join-Path $repoRoot 'tests/Aurequo.App.Tests/bin/x64/Release/net11.0-windows10.0.22621.0/Aurequo.App.Tests.exe'
$uiTestScript = Join-Path $PSScriptRoot 'Test-AurequoUi.ps1'
$runId = [guid]::NewGuid().ToString('N')
$resultsDirectory = Join-Path $repoRoot 'artifacts/perf'
$fixtureResultsPath = Join-Path $resultsDirectory "fixture-$runId.json"
$baselinePath = Join-Path $resultsDirectory "baseline-$runId.json"
$previousPerfResultPath = $env:AUREQUO_PERF_RESULT_PATH
$appProcess = $null

try {
    if (-not $NoBuild) {
        dotnet build $testProject -c Release -p:Platform=x64 -m:1 --nologo
        if ($LASTEXITCODE -ne 0) {
            throw 'Performance benchmark build failed.'
        }
    }

    if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) {
        throw "Application executable not found at '$appExe'. Build the Release x64 app first."
    }
    if (-not (Test-Path -LiteralPath $testExe -PathType Leaf)) {
        throw "UI test executable not found at '$testExe'."
    }

    $existingApp = Get-Process -Name 'Aurequo.App' -ErrorAction SilentlyContinue
    if ($null -ne $existingApp) {
        $pids = ($existingApp | ForEach-Object { $_.Id }) -join ', '
        throw "Aurequo is already running (PID $pids); no existing process was stopped. Close it and retry for a cold-start measurement."
    }

    New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null

    $startInfo = [Diagnostics.ProcessStartInfo]::new($appExe)
    $startInfo.WorkingDirectory = [IO.Path]::GetDirectoryName($appExe)
    $startInfo.UseShellExecute = $false
    $stopwatch = [Diagnostics.Stopwatch]::StartNew()
    $appProcess = [Diagnostics.Process]::Start($startInfo)
    if ($null -eq $appProcess) {
        throw 'Could not start Aurequo for the cold-start measurement.'
    }

    $windowReady = $false
    $startupDeadline = [DateTime]::UtcNow.AddSeconds(90)
    while ([DateTime]::UtcNow -lt $startupDeadline) {
        $appProcess.Refresh()
        if ($appProcess.HasExited) {
            throw "Aurequo exited during startup with code $($appProcess.ExitCode)."
        }
        if ($appProcess.MainWindowHandle -ne [IntPtr]::Zero) {
            $windowReady = $true
            break
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $windowReady) {
        throw 'Timed out waiting for Aurequo to create its first window.'
    }
    $stopwatch.Stop()
    $startupMilliseconds = $stopwatch.Elapsed.TotalMilliseconds

    Start-Sleep -Seconds $IdleSeconds
    $appProcess.Refresh()
    if ($appProcess.HasExited) {
        throw 'Aurequo exited before the idle memory sample was collected.'
    }
    $idleWorkingSetBytes = $appProcess.WorkingSet64

    $env:AUREQUO_PERF_RESULT_PATH = $fixtureResultsPath
    & $uiTestScript -NoBuild -Filter 'EmpiricalStressTests.SkillsFixture_600Items_MeasuresScanAndRender'
    if (-not (Test-Path -LiteralPath $fixtureResultsPath -PathType Leaf)) {
        throw 'The 600-skill UI benchmark did not complete successfully or did not write its metrics file.'
    }

    $fixtureMetrics = Get-Content -LiteralPath $fixtureResultsPath -Raw | ConvertFrom-Json
    $baseline = [ordered]@{
        measuredAtUtc = [DateTimeOffset]::UtcNow
        appExecutable = $appExe
        appStartupMilliseconds = [Math]::Round($startupMilliseconds, 2)
        idleSeconds = $IdleSeconds
        idleWorkingSetBytes = $idleWorkingSetBytes
        fixtureSkillCount = $fixtureMetrics.fixtureSkillCount
        scannedSkillCount = $fixtureMetrics.scannedSkillCount
        scanMilliseconds = $fixtureMetrics.scanMilliseconds
        renderMilliseconds = $fixtureMetrics.renderMilliseconds
    }
    $baseline | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $baselinePath -Encoding utf8
    Write-Host "Performance baseline saved to '$baselinePath'."
    Write-Host "Startup=$($baseline.appStartupMilliseconds)ms; idle=$($IdleSeconds)s/$idleWorkingSetBytes bytes; scan=$($fixtureMetrics.scanMilliseconds)ms; render=$($fixtureMetrics.renderMilliseconds)ms; fixture=$($fixtureMetrics.fixtureSkillCount)."
}
finally {
    if ($null -ne $previousPerfResultPath) {
        $env:AUREQUO_PERF_RESULT_PATH = $previousPerfResultPath
    }
    else {
        Remove-Item Env:\AUREQUO_PERF_RESULT_PATH -ErrorAction SilentlyContinue
    }

    if ($null -ne $appProcess) {
        try {
            if (-not $appProcess.HasExited) {
                [void]$appProcess.CloseMainWindow()
                if (-not $appProcess.WaitForExit(10000)) {
                    $appProcess.Kill()
                    [void]$appProcess.WaitForExit(5000)
                }
            }
        }
        finally {
            $appProcess.Dispose()
        }
    }
}