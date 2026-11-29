@echo off
setlocal
cd /d "%~dp0\.."
set "OUT_ZIP=%CD%\DesktopMemo_Server_V3_Deploy.zip"

echo Packaging server_v3 deployment bundle (excluding data, sqlite DB, runtime secrets)...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression; Add-Type -AssemblyName System.IO.Compression.FileSystem; $src='%~dp0'; $src=($src.TrimEnd('\')); $zip='%OUT_ZIP%'; if (Test-Path $zip) { Remove-Item $zip -Force }; $za=[System.IO.Compression.ZipFile]::Open($zip,[System.IO.Compression.ZipArchiveMode]::Create); try { Get-ChildItem $src -Recurse -File | ForEach-Object { $rel=$_.FullName.Substring($src.Length+1).Replace('\','/'); if ($rel -match '^(data/|node_modules/|test/|site_profile\.json$)' -or $rel -match '^releases/.*\.(exe|apk|ipa|zip)$') { return }; [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za,$_.FullName,'server_v3/'+$rel,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null }; $ex=Join-Path $src 'site_profile.example.json'; if (Test-Path $ex) { [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za,$ex,'server_v3/site_profile.json',[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null } } finally { $za.Dispose() }"

if errorlevel 1 (
    echo [FAILED] Failed to package DesktopMemo_Server_V3_Deploy.zip
    exit /b 1
)
echo [OK] Created "%OUT_ZIP%"
exit /b 0
