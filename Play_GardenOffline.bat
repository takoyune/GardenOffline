@echo off
setlocal
cd /d "%~dp0"

if not exist "private_server.exe" (
    echo [ERROR] private_server.exe not found in "%~dp0".
    pause
    exit /b 1
)

if not exist "muv_luv_girlsgardenx_cl.exe" (
    echo [ERROR] muv_luv_girlsgardenx_cl.exe not found in "%~dp0".
    pause
    exit /b 1
)

if not exist "winhttp.dll" (
    echo [ERROR] BepInEx 6 ^(IL2CPP win-x64^) is not installed in "%~dp0".
    echo Please download BepInEx-Unity.IL2CPP-win-x64 from:
    echo   https://builds.bepinex.dev/projects/bepinex_be
    echo Extract it into this folder first, then run Play_GardenOffline.bat again.
    pause
    exit /b 1
)

if not exist "doorstop_config.ini" (
    echo [ERROR] doorstop_config.ini not found. Please extract BepInEx 6 ^(IL2CPP win-x64^) into "%~dp0".
    pause
    exit /b 1
)

echo Stopping any previous private_server.exe...
taskkill /IM private_server.exe /F >nul 2>&1

echo Starting GardenOffline (private_server.exe) on http://127.0.0.1:5055...
echo (Auto-syncing local BestHTTP episode cache and master_data.bin on startup...)
start "GardenOffline" /min "%~dp0private_server.exe" --urls http://127.0.0.1:5055

echo Waiting 2 seconds for port 5055...
timeout /t 2 /nobreak >nul

echo Enabling BepInEx Doorstop for GardenOffline launch...
powershell -NoProfile -Command "(Get-Content 'doorstop_config.ini') -replace '^enabled\s*=\s*false','enabled = true' | Set-Content 'doorstop_config.ini'"

echo Launching muv_luv_girlsgardenx_cl.exe --private-server...
start "" /wait "%~dp0muv_luv_girlsgardenx_cl.exe" --private-server

echo Game exited. Restoring stock doorstop_config.ini (enabled = false) and stopping private_server.exe...
powershell -NoProfile -Command "(Get-Content 'doorstop_config.ini') -replace '^enabled\s*=\s*true','enabled = false' | Set-Content 'doorstop_config.ini'"
taskkill /IM private_server.exe /F >nul 2>&1
endlocal
