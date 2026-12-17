@echo off
rem Builds DOSBoxW11.exe on Windows. Double-click this file or run it from a command prompt.
rem Output: publish\DOSBoxW11\DOSBoxW11.exe (with DOSBox Staging in publish\DOSBoxW11\engine)
rem Options are passed to scripts\build.ps1, e.g.  build.cmd -NoEngine  or  build.cmd -FrameworkDependent
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul || goto :nosdk
dotnet --list-sdks | findstr /r "^[89]\. ^[1-9][0-9]\." >nul || goto :nosdk

rem Start Windows PowerShell with its own module path (a PowerShell 7 or WSL environment can break it).
set "PSModulePath="
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" %*
if errorlevel 1 goto :failed

echo.
echo Build complete: %~dp0publish\DOSBoxW11\DOSBoxW11.exe
if not defined CI pause
exit /b 0

:failed
echo.
echo The build failed. See the messages above.
if not defined CI pause
exit /b 1

:nosdk
echo.
echo The .NET 8 SDK (or newer) is required to build DOSBox W11 and was not found.
echo Install it with this command, then run build.cmd again:
echo.
echo     winget install Microsoft.DotNet.SDK.8
echo.
echo Or download it from https://dotnet.microsoft.com/download/dotnet/8.0
if not defined CI pause
exit /b 1
