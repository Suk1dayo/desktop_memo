@echo off
setlocal
cd /d "%~dp0\.."

where node >nul 2>nul
if errorlevel 1 (
    echo [ERROR] Node.js was not found in PATH. Please install Node.js 24 LTS first.
    pause
    exit /b 1
)

for /f "tokens=*" %%v in ('node -v') do set "NODE_VER=%%v"
echo [INFO] Starting DesktopMemo v3.0 Cloud Service (%NODE_VER%)...
echo [INFO] Config path: "%CD%\data\server_config.json"
echo [INFO] Press Ctrl+C to stop the server.
echo.

node --no-warnings=ExperimentalWarning src\index.js
set "EXIT_CODE=%ERRORLEVEL%"
if not "%EXIT_CODE%"=="0" (
    echo.
    echo [ERROR] Server exited with code %EXIT_CODE%.
    pause
)
exit /b %EXIT_CODE%
