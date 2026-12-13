@echo off
setlocal
cd /d "%~dp0"
echo Launching DesktopMemo Caddy HTTPS setup...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0enable_https_caddy.ps1" %*
set "ERR=%errorlevel%"
echo.
if not "%ERR%"=="0" (
    echo [FAILED] Caddy HTTPS setup exited with code %ERR%.
) else (
    echo [DONE] Caddy HTTPS setup finished.
)
pause
exit /b %ERR%
