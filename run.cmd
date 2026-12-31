@echo off
setlocal EnableExtensions
rem Use cmd's exit status, not a caller-provided ERRORLEVEL variable.
set "ERRORLEVEL="

set "MODE=release"
set "CLEAN_AFTER_EXIT=1"
set "APP_ARGS="

:parse_args
if "%~1"=="" goto args_done
if /I "%~1"=="debug" (
    set "MODE=debug"
    shift
    goto parse_args
)
if /I "%~1"=="--debug" (
    set "MODE=debug"
    shift
    goto parse_args
)
if /I "%~1"=="--no-clean" (
    set "CLEAN_AFTER_EXIT=0"
    shift
    goto parse_args
)
if /I "%~1"=="--keep-build" (
    set "CLEAN_AFTER_EXIT=0"
    shift
    goto parse_args
)
set "APP_ARGS=%APP_ARGS% %1"
shift
goto parse_args

:args_done
if /I "%MODE%"=="debug" goto build_debug

set "AOT_DIR=%~dp0src\Aurequo.App\bin\x64\Release\net11.0-windows10.0.22621.0\win-x64\publish"
set "APP_EXE=%AOT_DIR%\Aurequo.App.exe"
echo [Aurequo] Publishing Release Native AOT win-x64...
dotnet publish "%~dp0src\Aurequo.App\Aurequo.App.csproj" -c Release -r win-x64 -p:Platform=x64 -p:PublishAot=true -o "%AOT_DIR%" --nologo
if not "%ERRORLEVEL%"=="0" exit /b %ERRORLEVEL%
if not exist "%APP_EXE%" (
    >&2 echo [Aurequo] Publish output not found: "%APP_EXE%"
    exit /b 1
)
goto launch_app

:build_debug
set "APP_EXE=%~dp0src\Aurequo.App\bin\x64\Debug\net11.0-windows10.0.22621.0\Aurequo.App.exe"
echo [Aurequo] Building Debug x64...
dotnet build "%~dp0src\Aurequo.App\Aurequo.App.csproj" -c Debug -p:Platform=x64 --nologo
if not "%ERRORLEVEL%"=="0" exit /b %ERRORLEVEL%
if not exist "%APP_EXE%" (
    >&2 echo [Aurequo] Build output not found: "%APP_EXE%"
    exit /b 1
)

:launch_app
if "%CLEAN_AFTER_EXIT%"=="1" (
    echo [Aurequo] Launching app ^(bin/ and obj/ will be cleaned automatically after app exits^)...
) else (
    echo [Aurequo] Launching app ^(keeping bin/ and obj/^)...
)
"%APP_EXE%"%APP_ARGS%
set "APP_EXIT=%ERRORLEVEL%"

if not "%CLEAN_AFTER_EXIT%"=="1" exit /b %APP_EXIT%

rem Check if an Aurequo.App instance is still running from this repository's src\ directory.
tasklist /NH /FI "IMAGENAME eq Aurequo.App.exe" 2>nul | find /I "Aurequo.App.exe" >nul
if not "%ERRORLEVEL%"=="0" goto do_clean

powershell -NoProfile -Command "$src = [System.IO.Path]::GetFullPath('%~dp0src\'); $inRepo = Get-CimInstance Win32_Process -Filter 'Name=''Aurequo.App.exe''' -ErrorAction SilentlyContinue | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($src, [System.StringComparison]::OrdinalIgnoreCase) }; if ($inRepo) { exit 2 } else { exit 0 }" >nul 2>&1
if "%ERRORLEVEL%"=="2" (
    echo [Aurequo] Skipping bin/obj cleanup because Aurequo.App.exe is still running from this workspace.
    exit /b %APP_EXIT%
)

:do_clean
echo [Aurequo] App exited. Cleaning bin/ and obj/...
call :remove_dir "%~dp0src\Aurequo.App\bin"
call :remove_dir "%~dp0src\Aurequo.App\obj"
call :remove_dir "%~dp0src\Aurequo.Core\bin"
call :remove_dir "%~dp0src\Aurequo.Core\obj"
echo [Aurequo] Build outputs cleaned.
exit /b %APP_EXIT%

:remove_dir
set "TARGET_DIR=%~1"
if not exist "%TARGET_DIR%" exit /b 0
for /L %%I in (1,1,3) do (
    if exist "%TARGET_DIR%" rd /s /q "%TARGET_DIR%" 2>nul
    if not exist "%TARGET_DIR%" exit /b 0
    ping -n 2 127.0.0.1 >nul
)
if exist "%TARGET_DIR%" (
    >&2 echo [Aurequo] Warning: could not fully remove "%TARGET_DIR%" ^(files may still be locked^).
)
exit /b 0
