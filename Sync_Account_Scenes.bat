@echo off
setlocal
title GardenSandbox - Account Scene Downloader
cd /d "%~dp0"

if not exist "private_server.exe" (
    echo [ERROR] private_server.exe not found in "%~dp0".
    pause
    exit /b 1
)

"%~dp0private_server.exe" --sync-account
echo.
pause
endlocal
