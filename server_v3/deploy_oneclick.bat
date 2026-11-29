@echo off
setlocal
cd /d "%~dp0"

echo ========================================================
echo   DesktopMemo v3.0 Windows Server One-Click Deploy
echo ========================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy\install_windows_server.ps1" %*
set "ERR=%ERRORLEVEL%"
if not "%ERR%"=="0" (
    echo.
    echo [FAILED] Deployment exited with code %ERR%.
    pause
) else (
    echo.
    echo [DONE] Deployment completed. You can close this window or press any key.
    pause
)
exit /b %ERR%
