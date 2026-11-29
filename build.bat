@echo off
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "REF_ROOT=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found at %CSC%
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; $cli='%~1'; $envUrl=$env:DESKTOPMEMO_SERVER_URL; $file=Join-Path '%~dp0' 'build_server_url.txt'; $raw=''; if (-not [string]::IsNullOrWhiteSpace($cli)) { $raw=$cli } elseif (-not [string]::IsNullOrWhiteSpace($envUrl)) { $raw=$envUrl } elseif (Test-Path $file) { foreach ($line in (Get-Content $file -Encoding UTF8)) { $t=$line.Trim(); if ($t -and -not $t.StartsWith('#')) { $raw=$t; break } } }; if ([string]::IsNullOrWhiteSpace($raw)) { $raw='http://62.234.140.206' }; $url=$raw.Trim().TrimEnd('/'); if ($url -notmatch '^https?://') { throw ('Invalid built-in server URL: ' + $url) }; Write-Host ('[INFO] Built-in Cloud Server URL: ' + $url); $q=[string][char]34; $nl=[Environment]::NewLine; $esc=$url.Replace('\','\\').Replace($q, '\'+$q); $cs='namespace DesktopMemo' + $nl + '{' + $nl + '    public static partial class AppMeta' + $nl + '    {' + $nl + '        public const string BuiltInCloudServerUrl = ' + $q + $esc + $q + ';' + $nl + '    }' + $nl + '}' + $nl; $out=Join-Path '%~dp0' 'src\BuildConfig.cs'; [System.IO.File]::WriteAllText($out, $cs, (New-Object System.Text.UTF8Encoding($false)))"
if errorlevel 1 (
    echo [FAILED] Failed to configure built-in cloud server URL.
    exit /b 1
)

echo Compiling DesktopMemo.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /utf8output ^
  /win32manifest:"%~dp0src\app.manifest" ^
  /win32icon:"%~dp0src\app.ico" ^
  /r:"%REF_ROOT%\WPF\PresentationCore.dll" ^
  /r:"%REF_ROOT%\WPF\PresentationFramework.dll" ^
  /r:"%REF_ROOT%\WPF\WindowsBase.dll" ^
  /r:"%REF_ROOT%\System.Xaml.dll" ^
  /r:"%REF_ROOT%\System.Windows.Forms.dll" ^
  /r:"%REF_ROOT%\System.Drawing.dll" ^
  /r:"%REF_ROOT%\System.Net.Http.dll" ^
  /r:"%REF_ROOT%\System.Web.Extensions.dll" ^
  /r:"%REF_ROOT%\System.Runtime.Serialization.dll" ^
  /out:"%~dp0DesktopMemo.exe" ^
  "%~dp0src\*.cs"
if errorlevel 1 (
    echo [FAILED] DesktopMemo.exe compilation failed.
    exit /b 1
)
echo [OK] Built "%~dp0DesktopMemo.exe"

echo Compiling DesktopMemoServer.exe ...
"%CSC%" /nologo /target:exe /platform:anycpu /optimize+ /codepage:65001 /utf8output ^
  /win32icon:"%~dp0src\app.ico" ^
  /r:"%REF_ROOT%\System.Net.Http.dll" ^
  /r:"%REF_ROOT%\System.Web.Extensions.dll" ^
  /r:"%REF_ROOT%\System.Runtime.Serialization.dll" ^
  /out:"%~dp0DesktopMemoServer.exe" ^
  "%~dp0server_src\ServerProgram.cs" "%~dp0src\BuildConfig.cs" "%~dp0src\Models.cs" "%~dp0src\StorageService.cs" "%~dp0src\AiSortService.cs"
if errorlevel 1 (
    echo [FAILED] DesktopMemoServer.exe compilation failed.
    exit /b 1
)
echo [OK] Built "%~dp0DesktopMemoServer.exe"
exit /b 0
