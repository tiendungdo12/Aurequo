@echo off
setlocal EnableExtensions
rem Use cmd's exit status, not a caller-provided ERRORLEVEL variable.
set "ERRORLEVEL="
if /I "%~1"=="debug" goto run_debug
if /I "%~1"=="--debug" goto run_debug
set "AOT_DIR=%~dp0src\Aurequo.App\bin\x64\Release\net11.0-windows10.0.22621.0\win-x64\publish"
set "AOT_EXE=%AOT_DIR%\Aurequo.App.exe"
echo [Aurequo] Publishing Release Native AOT win-x64...
dotnet publish "%~dp0src\Aurequo.App\Aurequo.App.csproj" -c Release -r win-x64 -p:Platform=x64 -p:PublishAot=true -o "%AOT_DIR%" --nologo
if not "%ERRORLEVEL%"=="0" exit /b %ERRORLEVEL%
if not exist "%AOT_EXE%" (
    >&2 echo [Aurequo] Publish output not found: "%AOT_EXE%"
    exit /b 1
)
"%AOT_EXE%" %* | more
exit /b %ERRORLEVEL%

:run_debug
set "DBG_EXE=%~dp0src\Aurequo.App\bin\x64\Debug\net11.0-windows10.0.22621.0\Aurequo.App.exe"
echo [Aurequo] Building Debug x64...
dotnet build "%~dp0src\Aurequo.App\Aurequo.App.csproj" -c Debug -p:Platform=x64 --nologo
if not "%ERRORLEVEL%"=="0" exit /b %ERRORLEVEL%
if not exist "%DBG_EXE%" (
    >&2 echo [Aurequo] Build output not found: "%DBG_EXE%"
    exit /b 1
)
"%DBG_EXE%" %* | more
exit /b %ERRORLEVEL%
