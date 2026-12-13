#requires -Version 5.1
<#
.SYNOPSIS
    为 DesktopMemo server_v3 一键启用 Windows Server Caddy 反向代理与 HTTPS (支持 gyer.top 自动证书或导入 PEM/KEY 证书)。
#>
[CmdletBinding()]
param(
    [string]$Domain = "gyer.top",
    [string]$Email = "",
    [int]$UpstreamPort = 8780,
    [string]$InstallDir = "C:\DesktopMemo\caddy",
    [string]$CaddyExe = "",
    [string]$CertFile = "",
    [string]$KeyFile = "",
    [switch]$NonInteractive
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole(
        [Security.Principal.WindowsBuiltInRole]::Administrator
    )
}

function Test-ValidCaddyExe {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) {
        return $false
    }
    try {
        $fi = Get-Item -LiteralPath $Path -ErrorAction Stop
        if ($fi.Length -lt 10MB) { return $false }
        $fs = [System.IO.File]::OpenRead($Path)
        try {
            $b0 = $fs.ReadByte()
            $b1 = $fs.ReadByte()
            if ($b0 -ne 0x4D -or $b1 -ne 0x5A) { return $false }
        } finally {
            $fs.Dispose()
        }
        $verOut = & $Path version 2>&1
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace(($verOut | Out-String))) {
            return $false
        }
        return $true
    } catch {
        return $false
    }
}

function Expand-CaddyZip {
    param(
        [string]$ZipPath,
        [string]$DestExePath
    )
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $za = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $entry = $za.Entries | Where-Object { $_.Name -ieq "caddy.exe" } | Select-Object -First 1
        if (-not $entry) {
            throw "压缩包中未找到 caddy.exe"
        }
        $inStream = $entry.Open()
        try {
            $outStream = [System.IO.File]::Create($DestExePath)
            try {
                $inStream.CopyTo($outStream)
            } finally {
                $outStream.Dispose()
            }
        } finally {
            $inStream.Dispose()
        }
    } finally {
        $za.Dispose()
    }
}

if (-not (Test-IsAdmin)) {
    Write-Host "[错误] 请右键「以管理员身份运行」本脚本（绑定 80/443 端口、修改防火墙与计划任务需要管理员权限）。" -ForegroundColor Red
    exit 1
}

$DeployDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ServerRoot = Split-Path -Parent $DeployDir
$nodeTaskName = "DesktopMemoCloudV3"

# 自动探测服务器上正在运行的 DesktopMemoCloudV3 实际部署目录（避免误改桌面临时解压目录）
$existingNodeTask = Get-ScheduledTask -TaskName $nodeTaskName -ErrorAction SilentlyContinue
if ($existingNodeTask -and $existingNodeTask.Actions -and $existingNodeTask.Actions.Count -gt 0) {
    $taskWorkDir = [string]$existingNodeTask.Actions[0].WorkingDirectory
    if (-not [string]::IsNullOrWhiteSpace($taskWorkDir)) {
        $taskWorkDir = $taskWorkDir.Trim().Trim('"').TrimEnd('\')
        if ((Test-Path -LiteralPath $taskWorkDir) -and (Test-Path -LiteralPath (Join-Path $taskWorkDir "src\index.js"))) {
            if ($taskWorkDir -ine $ServerRoot.TrimEnd('\')) {
                Write-Host "[提示] 检测到线上已有 DesktopMemo 部署目录，将直接更新它：$taskWorkDir" -ForegroundColor Cyan
                $ServerRoot = $taskWorkDir
            }
        }
    }
}

$ProfilePath = Join-Path $ServerRoot "site_profile.json"
$ExamplePath = Join-Path $ServerRoot "site_profile.example.json"
$EntryScript = Join-Path $ServerRoot "src\index.js"
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$defaultEmail = ""
if (Test-Path -LiteralPath $ProfilePath) {
    try {
        $tmpProf = Get-Content -Path $ProfilePath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($tmpProf.filing -and -not [string]::IsNullOrWhiteSpace([string]$tmpProf.filing.contactEmail)) {
            $defaultEmail = ([string]$tmpProf.filing.contactEmail).Trim()
        } elseif ($tmpProf.admin -and $tmpProf.admin.emails -and $tmpProf.admin.emails.Count -gt 0) {
            $defaultEmail = ([string]$tmpProf.admin.emails[0]).Trim()
        }
    } catch { }
}
if ([string]::IsNullOrWhiteSpace($Email)) {
    $Email = $defaultEmail
}

if (-not $NonInteractive -and [Environment]::UserInteractive) {
    Write-Host ""
    Write-Host "======== DesktopMemo Windows Server HTTPS (Caddy) 一键配置 ========" -ForegroundColor Cyan
    Write-Host "目标服务目录：$ServerRoot" -ForegroundColor Gray
    $inDomain = Read-Host "请输入已备案并解析到本服务器的域名 [$Domain]"
    if (-not [string]::IsNullOrWhiteSpace($inDomain)) {
        $Domain = $inDomain.Trim()
    }

    if ([string]::IsNullOrWhiteSpace($CertFile)) {
        Write-Host ""
        Write-Host "证书模式说明：" -ForegroundColor Gray
        Write-Host "  - 直接回车：使用 Caddy 自动申请并永久自动续期免费 HTTPS 证书（推荐）" -ForegroundColor Gray
        Write-Host "  - 或输入腾讯云 Nginx 版证书 (.pem / .crt) 的本机完整路径以使用手动证书" -ForegroundColor Gray
        $inCert = Read-Host "可选手动证书路径 (.pem/.crt，推荐直接回车自动申请)"
        if (-not [string]::IsNullOrWhiteSpace($inCert)) {
            $CertFile = $inCert.Trim().Trim('"')
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($CertFile) -and [string]::IsNullOrWhiteSpace($KeyFile)) {
        $inKey = Read-Host "请输入对应私钥文件路径 (例如 gyer.top.key)"
        $KeyFile = $inKey.Trim().Trim('"')
    }

    if ([string]::IsNullOrWhiteSpace($CertFile)) {
        $emailPrompt = if ([string]::IsNullOrWhiteSpace($Email)) { "请输入用于接收证书到期通知的邮箱（可留空）" } else { "证书到期通知邮箱 [$Email]" }
        $inEmail = Read-Host $emailPrompt
        if (-not [string]::IsNullOrWhiteSpace($inEmail)) {
            $Email = $inEmail.Trim()
        }
    }
}

$Domain = $Domain.Trim().TrimEnd("/")
if ($Domain -match "^https?://(.+)$") {
    $Domain = $Matches[1]
}
if ([string]::IsNullOrWhiteSpace($Domain)) {
    throw "域名不能为空。"
}

$useManualCert = -not [string]::IsNullOrWhiteSpace($CertFile)
if ($useManualCert) {
    if (-not (Test-Path -LiteralPath $CertFile)) { throw "未找到指定的证书文件: $CertFile" }
    if ([string]::IsNullOrWhiteSpace($KeyFile) -or -not (Test-Path -LiteralPath $KeyFile)) { throw "未找到对应的私钥文件: $KeyFile" }
}

# ---------- [1/5] 切换 Node 后端至回环端口并重启 DesktopMemoCloudV3 ----------
Write-Host ""
Write-Host "[1/5] 更新 server_v3 配置并切换 Node 服务至端口 $UpstreamPort ..." -ForegroundColor Cyan

if (Test-Path -LiteralPath $ProfilePath) {
    $profile = Get-Content -Path $ProfilePath -Raw -Encoding UTF8 | ConvertFrom-Json
} elseif (Test-Path -LiteralPath $ExamplePath) {
    $profile = Get-Content -Path $ExamplePath -Raw -Encoding UTF8 | ConvertFrom-Json
} else {
    throw "未找到 site_profile.json 或 site_profile.example.json ($ServerRoot)"
}

$oldPort = if ($profile.server -and $profile.server.port) { [int]$profile.server.port } else { 80 }
if (-not $profile.server) {
    $profile | Add-Member -NotePropertyName "server" -NotePropertyValue ([pscustomobject]@{})
}
$profile.server.host = "127.0.0.1"
$profile.server.port = $UpstreamPort
$profile.server.publicBaseUrl = "https://$Domain"
$profile.server.trustProxy = $true

$profileJson = $profile | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($ProfilePath, $profileJson + "`n", $Utf8NoBom)
Write-Host "      已更新 site_profile.json (127.0.0.1:$UpstreamPort, publicBaseUrl=https://$Domain)" -ForegroundColor Green

Stop-ScheduledTask -TaskName $nodeTaskName -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 600

try {
    foreach ($pCheck in @($oldPort, 80, $UpstreamPort) | Select-Object -Unique) {
        $conns = Get-NetTCPConnection -LocalPort $pCheck -State Listen -ErrorAction SilentlyContinue
        foreach ($c in $conns) {
            $proc = Get-Process -Id $c.OwningProcess -ErrorAction SilentlyContinue
            if ($proc -and $proc.ProcessName -eq "node") {
                Write-Host "      停止旧 Node 进程 (PID $($proc.Id), Port $pCheck)..."
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            } elseif ($pCheck -eq 80 -and $proc -and $proc.ProcessName -ne "caddy") {
                Write-Host "      [警告] 端口 80 当前正被其他程序 ($($proc.ProcessName), PID $($proc.Id)) 占用，Caddy 可能无法绑定 80 端口。" -ForegroundColor Yellow
            }
        }
    }
} catch { }

$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if (-not $nodeCmd) {
    throw "未检测到 Node.js，请确认已安装 Node.js 24 LTS 并加入系统 PATH。"
}
if (-not (Test-Path -LiteralPath $EntryScript)) {
    throw "未找到服务端入口脚本: $EntryScript"
}

$nAction = New-ScheduledTaskAction -Execute $nodeCmd.Source -Argument "--no-warnings=ExperimentalWarning `"$EntryScript`"" -WorkingDirectory $ServerRoot
$nTrigger = New-ScheduledTaskTrigger -AtStartup
$nSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 0) -StartWhenAvailable
$nPrincipal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName $nodeTaskName -Action $nAction -Trigger $nTrigger -Settings $nSettings -Principal $nPrincipal -Force | Out-Null
Start-ScheduledTask -TaskName $nodeTaskName -ErrorAction SilentlyContinue

$nodeOk = $false
for ($i = 0; $i -lt 12; $i++) {
    Start-Sleep -Milliseconds 650
    try {
        $h = Invoke-RestMethod -Uri "http://127.0.0.1:$UpstreamPort/api/health" -TimeoutSec 2
        if ($h.ok) {
            $nodeOk = $true
            break
        }
    } catch { }
}

if (-not $nodeOk) {
    Write-Host "      计划任务未立即拉起，尝试直接以后台方式启动 Node 服务..." -ForegroundColor Yellow
    Start-Process -FilePath $nodeCmd.Source -ArgumentList "--no-warnings=ExperimentalWarning `"$EntryScript`"" -WorkingDirectory $ServerRoot -WindowStyle Minimized | Out-Null
    for ($i = 0; $i -lt 8; $i++) {
        Start-Sleep -Milliseconds 650
        try {
            $h = Invoke-RestMethod -Uri "http://127.0.0.1:$UpstreamPort/api/health" -TimeoutSec 2
            if ($h.ok) {
                $nodeOk = $true
                break
            }
        } catch { }
    }
}

if ($nodeOk) {
    Write-Host "      Node 上游服务已在 127.0.0.1:$UpstreamPort 就绪。" -ForegroundColor Green
} else {
    Write-Host "      [警告] 127.0.0.1:$UpstreamPort 仍未响应，请手动测试: node `"$EntryScript`"" -ForegroundColor Yellow
}

# ---------- [2/5] 准备并校验 caddy.exe（自动清理损坏文件并多镜像下载） ----------
Write-Host "[2/5] 准备 Caddy 主程序..." -ForegroundColor Cyan
if (-not (Test-Path -LiteralPath $InstallDir)) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
}
$caddyPath = Join-Path $InstallDir "caddy.exe"
$bundledCaddy = Join-Path $DeployDir "caddy.exe"

if (-not [string]::IsNullOrWhiteSpace($CaddyExe)) {
    if (-not (Test-ValidCaddyExe $CaddyExe)) { throw "指定的 Caddy 无效或已损坏: $CaddyExe" }
    Copy-Item -LiteralPath $CaddyExe -Destination $caddyPath -Force
} elseif (Test-ValidCaddyExe $bundledCaddy) {
    Copy-Item -LiteralPath $bundledCaddy -Destination $caddyPath -Force
}

if (-not (Test-ValidCaddyExe $caddyPath)) {
    if (Test-Path -LiteralPath $caddyPath) {
        $badLen = (Get-Item -LiteralPath $caddyPath).Length
        Write-Host "      检测到损坏或不完整的旧 caddy.exe (${badLen} bytes)，已删除并将重新下载..." -ForegroundColor Yellow
        Remove-Item -LiteralPath $caddyPath -Force -ErrorAction SilentlyContinue
    }

    $ProgressPreference = "SilentlyContinue"
    $caddySources = @(
        @{ Type = "zip"; Label = "GitHub Releases (v2.11.9 ZIP)"; Url = "https://github.com/caddyserver/caddy/releases/download/v2.11.9/caddy_2.11.9_windows_amd64.zip" },
        @{ Type = "zip"; Label = "GitHub Mirror (v2.11.9 ZIP)"; Url = "https://gh-proxy.com/https://github.com/caddyserver/caddy/releases/download/v2.11.9/caddy_2.11.9_windows_amd64.zip" },
        @{ Type = "exe"; Label = "Caddy 官方在线编译接口"; Url = "https://caddyserver.com/api/download?os=windows&arch=amd64" }
    )

    foreach ($src in $caddySources) {
        Write-Host "      尝试下载 Caddy: $($src.Label) ..." -ForegroundColor Gray
        $tmpZip = Join-Path $env:TEMP ("caddy_dl_" + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".zip")
        try {
            if ($src.Type -eq "zip") {
                Invoke-WebRequest -Uri $src.Url -OutFile $tmpZip -TimeoutSec 240 -UseBasicParsing
                Expand-CaddyZip -ZipPath $tmpZip -DestExePath $caddyPath
            } else {
                Invoke-WebRequest -Uri $src.Url -OutFile $caddyPath -TimeoutSec 240 -UseBasicParsing
            }
            if (Test-ValidCaddyExe $caddyPath) {
                break
            }
            Remove-Item -LiteralPath $caddyPath -Force -ErrorAction SilentlyContinue
        } catch {
            Write-Host "      该下载源失败 ($($_.Exception.Message))" -ForegroundColor Yellow
            Remove-Item -LiteralPath $caddyPath -Force -ErrorAction SilentlyContinue
        } finally {
            Remove-Item -LiteralPath $tmpZip -Force -ErrorAction SilentlyContinue
        }
    }
}

if (-not (Test-ValidCaddyExe $caddyPath)) {
    throw "自动下载 Caddy 失败。请在本地电脑下载 https://github.com/caddyserver/caddy/releases/download/v2.11.9/caddy_2.11.9_windows_amd64.zip ，解压出 caddy.exe 放到 $caddyPath（或放到 $DeployDir\caddy.exe），然后重新运行 enable_https_caddy.bat。"
}

Write-Host ("      Caddy 版本: " + (& $caddyPath version)) -ForegroundColor Green

# ---------- [3/5] 生成并校验 Caddyfile ----------
Write-Host "[3/5] 生成并校验 Caddyfile..." -ForegroundColor Cyan
$logDir = Join-Path $InstallDir "logs"
if (-not (Test-Path -LiteralPath $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}
$logPathForward = (Join-Path $logDir "access.log").Replace("\", "/")
$caddyfile = Join-Path $InstallDir "Caddyfile"

$globalLines = @()
if (-not $useManualCert -and -not [string]::IsNullOrWhiteSpace($Email)) {
    $globalLines += "{"
    $globalLines += "    email $Email"
    $globalLines += "}"
    $globalLines += ""
}

$tlsLine = ""
if ($useManualCert) {
    $certDir = Join-Path $InstallDir "certs"
    if (-not (Test-Path -LiteralPath $certDir)) { New-Item -ItemType Directory -Path $certDir -Force | Out-Null }
    $destCert = Join-Path $certDir (Split-Path -Leaf $CertFile)
    $destKey = Join-Path $certDir (Split-Path -Leaf $KeyFile)
    Copy-Item -LiteralPath $CertFile -Destination $destCert -Force
    Copy-Item -LiteralPath $KeyFile -Destination $destKey -Force
    $tlsLine = "    tls `"$($destCert.Replace('\', '/'))`" `"$($destKey.Replace('\', '/'))`""
}

$siteBlock = @"
$Domain {
$tlsLine
    encode zstd gzip

    request_body {
        max_size 110MB
    }

    reverse_proxy 127.0.0.1:$UpstreamPort {
        header_up X-Real-IP {remote_host}
        header_up X-Forwarded-Proto {scheme}
    }

    log {
        output file "$logPathForward" {
            roll_size 10mb
            roll_keep 5
        }
        format console
    }

    header {
        X-Content-Type-Options "nosniff"
        Referrer-Policy "strict-origin-when-cross-origin"
        -Server
    }
}
"@

$fullCaddyfile = ($globalLines -join "`r`n") + $siteBlock
[System.IO.File]::WriteAllText($caddyfile, $fullCaddyfile, $Utf8NoBom)

& $caddyPath fmt --overwrite $caddyfile | Out-Null
& $caddyPath validate --config $caddyfile --adapter caddyfile
if ($LASTEXITCODE -ne 0) {
    throw "Caddyfile 校验失败，请检查配置内容。"
}
Write-Host "      Caddyfile 校验通过: $caddyfile" -ForegroundColor Green

# ---------- [4/5] 配置 Windows 防火墙 (放行 80/443，屏蔽直连上游端口) ----------
Write-Host "[4/5] 配置 Windows 防火墙 (放行 TCP 80 / 443)..." -ForegroundColor Cyan
foreach ($p in 80, 443) {
    $rName = "DesktopMemo HTTPS (Port $p)"
    Get-NetFirewallRule -DisplayName $rName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    New-NetFirewallRule -DisplayName $rName -Direction Inbound -Protocol TCP -LocalPort $p -Action Allow -Profile Any | Out-Null
}
Get-NetFirewallRule -DisplayName "DesktopMemo Cloud v3 (Port 80)" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
Get-NetFirewallRule -DisplayName "DesktopMemo Cloud v3 (Port $UpstreamPort)" -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
$blockName = "DesktopMemo Block Direct $UpstreamPort"
Get-NetFirewallRule -DisplayName $blockName -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName $blockName -Direction Inbound -Protocol TCP -LocalPort $UpstreamPort -Action Block -Profile Any | Out-Null
Write-Host "      防火墙已就绪 (公网仅暴露 80/443，上游 127.0.0.1:$UpstreamPort 仅本机回环可用)" -ForegroundColor Green

# ---------- [5/5] 注册开机自启并启动 Caddy ----------
Write-Host "[5/5] 注册开机自启计划任务 (DesktopMemoCaddyV3) 并启动..." -ForegroundColor Cyan
foreach ($oldTask in @("DesktopMemoCaddy", "DesktopMemoCaddyV3")) {
    Get-ScheduledTask -TaskName $oldTask -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue
}
Get-Process caddy -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

$cAction = New-ScheduledTaskAction -Execute $caddyPath -Argument "run --config `"$caddyfile`" --adapter caddyfile" -WorkingDirectory $InstallDir
$cTrigger = New-ScheduledTaskTrigger -AtStartup
$cSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 0) -StartWhenAvailable
$cPrincipal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName "DesktopMemoCaddyV3" -Action $cAction -Trigger $cTrigger -Settings $cSettings -Principal $cPrincipal -Force | Out-Null
Start-ScheduledTask -TaskName "DesktopMemoCaddyV3"
Start-Sleep -Seconds 5

$caddyProc = Get-Process caddy -ErrorAction SilentlyContinue
if ($caddyProc) {
    Write-Host "      Caddy 已启动运行 (PID $($caddyProc[0].Id))" -ForegroundColor Green
} else {
    Write-Host "      [警告] 未检测到 caddy 进程，请检查任务计划程序 DesktopMemoCaddyV3 或尝试命令行运行: `"$caddyPath`" run --config `"$caddyfile`"" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "================== Caddy HTTPS 配置完成 ==================" -ForegroundColor Cyan
Write-Host "服务端实际目录 : $ServerRoot"
Write-Host "HTTPS 访问地址 : https://$Domain" -ForegroundColor Green
Write-Host "证书模式       : $(if ($useManualCert) { '手动导入证书 (需到期前替换)' } else { 'Caddy 自动签发与永久自动续期' })" -ForegroundColor Green
Write-Host "上游 Node 地址 : http://127.0.0.1:$UpstreamPort"
Write-Host "Caddyfile      : $caddyfile"
Write-Host "日志目录       : $logDir"
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "重要提示：请务必在云厂商（腾讯云/阿里云）安全组放行 入站 TCP 80 和 TCP 443！" -ForegroundColor Yellow
Write-Host "若使用自动证书，首次用浏览器访问 https://$Domain/api/health 会等待 5~20 秒自动签发证书。" -ForegroundColor Yellow
