@echo off
rem Double-click to build Display Prompt and install it for all users.
rem Asks for administrator rights (needed to install into Program Files).
cd /d "%~dp0"

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo Asking for administrator rights...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

where dotnet >nul 2>&1
if %errorlevel% neq 0 (
    echo.
    echo The .NET 8 SDK is needed to build Display Prompt. Installing it now...
    winget install --id Microsoft.DotNet.SDK.8 -e --accept-source-agreements --accept-package-agreements
    echo.
    echo .NET is installed. Please close this window and double-click "Build and Install.cmd" again.
    pause
    exit /b
)

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
echo.
pause
