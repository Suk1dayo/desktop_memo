param(
    [int]$Port = 0,
    [string]$PublicBaseUrl = "",
    [string]$AdminEmail = "",
    [string]$IcpNumber = "",
    [switch]$ReviewMode,
    [switch]$NonInteractive,
    [switch]$InstallStartupTask = $true
)

$ErrorActionPreference = "Stop"
$DeployDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ServerRoot = Split-Path -Parent $DeployDir
$DataDir = Join-Path $ServerRoot "data"
$ProfilePath = Join-Path $ServerRoot "site_profile.json"
$ExamplePath = Join-Path $ServerRoot "site_profile.example.json"
$SecretsPath = Join-Path $DataDir "runtime_secrets.json"
$EntryScript = Join-Path $ServerRoot "src\index.js"

$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if (-not $nodeCmd) {
    Write-Host "[错误] 未检测到 Node.js，请先在 Windows Server 安装 Node.js 24 LTS (https://nodejs.org/)。" -ForegroundColor Red
    exit 1
}

$nodeVerRaw = (& $nodeCmd.Source -v).Trim()
Write-Host "[1/5] 已检测到 Node.js $nodeVerRaw ($($nodeCmd.Source))" -ForegroundColor Cyan

if (-not (Test-Path $DataDir)) {
    New-Item -ItemType Directory -Path $DataDir | Out-Null
}

# 读取或初始化 site_profile.json
if (Test-Path $ProfilePath) {
    $profile = Get-Content -Path $ProfilePath -Raw -Encoding UTF8 | ConvertFrom-Json
} elseif (Test-Path $ExamplePath) {
    $profile = Get-Content -Path $ExamplePath -Raw -Encoding UTF8 | ConvertFrom-Json
} else {
    throw "未找到 site_profile.example.json"
}

$curPort = if ($Port -gt 0) { $Port } elseif ($profile.server.port) { [int]$profile.server.port } else { 8780 }
$curUrl = if (-not [string]::IsNullOrWhiteSpace($PublicBaseUrl)) { $PublicBaseUrl.Trim().TrimEnd("/") } else { [string]$profile.server.publicBaseUrl }
$curAdmin = if (-not [string]::IsNullOrWhiteSpace($AdminEmail)) { $AdminEmail.Trim().ToLowerInvariant() } elseif ($profile.admin.emails -and $profile.admin.emails.Count -gt 0) { [string]$profile.admin.emails[0] } else { "admin@example.com" }
$curIcp = if (-not [string]::IsNullOrWhiteSpace($IcpNumber)) { $IcpNumber.Trim() } else { [string]$profile.filing.icpNumber }

if (-not $NonInteractive -and [Environment]::UserInteractive) {
    Write-Host ""
    Write-Host "------ 快捷配置向导 (直接回车保留括号内默认值) ------" -ForegroundColor Yellow
    $inPort = Read-Host "服务监听端口 [$curPort]"
    if (-not [string]::IsNullOrWhiteSpace($inPort)) { $curPort = [int]$inPort }

    $inAdmin = Read-Host "管理员邮箱(登录后可见 /admin 后台) [$curAdmin]"
    if (-not [string]::IsNullOrWhiteSpace($inAdmin)) { $curAdmin = $inAdmin.Trim().ToLowerInvariant() }

    $inUrl = Read-Host "公网访问域名 URL (如 https://example.com，纯IP测试可留空) [$curUrl]"
    if (-not [string]::IsNullOrWhiteSpace($inUrl)) { $curUrl = $inUrl.Trim().TrimEnd("/") }

    $inIcp = Read-Host "ICP 备案号 [$curIcp]"
    if (-not [string]::IsNullOrWhiteSpace($inIcp)) {
        $curIcp = $inIcp.Trim()
        $profile.filing.isSampleIcp = $false
    }
}

$profile.server.port = $curPort
$profile.server.publicBaseUrl = $curUrl
$profile.admin.emails = @($curAdmin)
if (-not [string]::IsNullOrWhiteSpace($curIcp)) {
    $profile.filing.icpNumber = $curIcp
    if (-not [string]::IsNullOrWhiteSpace($IcpNumber)) {
        $profile.filing.isSampleIcp = $false
    }
}
if ($PSBoundParameters.ContainsKey("ReviewMode")) {
    $profile.filing.reviewMode = [bool]$ReviewMode
}

$profileJson = $profile | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($ProfilePath, $profileJson + "`n", (New-Object System.Text.UTF8Encoding($false)))
Write-Host "[2/5] 已写入配置文件: $ProfilePath" -ForegroundColor Green

# 读取或生成机器安全密钥到 runtime_secrets.json
$rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
function New-HexSecret([int]$byteLen) {
    $buf = New-Object byte[] $byteLen
    $rng.GetBytes($buf)
    return ([System.BitConverter]::ToString($buf) -replace "-", "").ToLowerInvariant()
}

if (Test-Path $SecretsPath) {
    $secrets = Get-Content -Path $SecretsPath -Raw -Encoding UTF8 | ConvertFrom-Json
} else {
    $secrets = [pscustomobject]@{
        jwtSecret = ""
        masterKeyHex = ""
        adminToken = ""
        tokenTtlDays = 30
        allowDevCodeInConsole = $true
    }
}
if ([string]::IsNullOrWhiteSpace([string]$secrets.jwtSecret) -or ([string]$secrets.jwtSecret).Length -lt 32) {
    $secrets.jwtSecret = New-HexSecret 32
}
if ([string]::IsNullOrWhiteSpace([string]$secrets.masterKeyHex) -or ([string]$secrets.masterKeyHex).Length -ne 64) {
    $secrets.masterKeyHex = New-HexSecret 32
}
if ([string]::IsNullOrWhiteSpace([string]$secrets.adminToken) -or ([string]$secrets.adminToken).Length -lt 16) {
    $secrets.adminToken = New-HexSecret 24
}
$secretsJson = $secrets | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText($SecretsPath, $secretsJson + "`n", (New-Object System.Text.UTF8Encoding($false)))

# 放行 Windows 防火墙端口
$ruleName = "DesktopMemo Cloud v3 (Port $curPort)"
Write-Host "[3/5] 正在配置 Windows 防火墙入站规则 (TCP $curPort)..."
try {
    $existing = Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    if ($existing) {
        Remove-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue
    }
    New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $curPort -Action Allow | Out-Null
    Write-Host "      已放行 TCP 端口 $curPort" -ForegroundColor Green
} catch {
    Write-Host "      [提示] 放行防火墙需要管理员权限: $($_.Exception.Message)" -ForegroundColor Yellow
}

# 注册开机自启后台任务并重启
if ($InstallStartupTask) {
    $taskName = "DesktopMemoCloudV3"
    Write-Host "[4/5] 正在注册开机自启后台任务 ($taskName)..."
    try {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        $action = New-ScheduledTaskAction -Execute $nodeCmd.Source -Argument "--no-warnings=ExperimentalWarning `"$EntryScript`"" -WorkingDirectory $ServerRoot
        $trigger = New-ScheduledTaskTrigger -AtStartup
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 0)
        Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Write-Host "      已注册并启动后台任务 $taskName。" -ForegroundColor Green
    } catch {
        Write-Host "      [提示] 创建计划任务需要管理员权限，改为直接启动后台进程: $($_.Exception.Message)" -ForegroundColor Yellow
        Start-Process -FilePath $nodeCmd.Source -ArgumentList "--no-warnings=ExperimentalWarning `"$EntryScript`"" -WorkingDirectory $ServerRoot -WindowStyle Minimized
    }
}

# 健康检查
Write-Host "[5/5] 正在进行服务健康检查..."
Start-Sleep -Seconds 2
try {
    $health = Invoke-RestMethod -Uri "http://127.0.0.1:$curPort/api/health" -TimeoutSec 5
    if ($health.ok) {
        Write-Host "      服务健康状态正常: $($health.version)" -ForegroundColor Green
    }
} catch {
    Write-Host "      [提示] 本机健康检查未立即响应，可手动运行 deploy\start_server_v3.bat 查看控制台输出。" -ForegroundColor Yellow
}

Write-Host ""
Write-Host "================ DesktopMemo v3.0 部署完成 ================" -ForegroundColor Cyan
Write-Host "官网访问地址 : http://127.0.0.1:$curPort/"
Write-Host "管理员后台   : http://127.0.0.1:$curPort/admin  (允许邮箱: $curAdmin)" -ForegroundColor Yellow
Write-Host "可修改配置   : $ProfilePath"
Write-Host "提示：请先在官网注册管理员邮箱 $curAdmin，再登录访问 /admin 上传新版安装包与修改备案信息。"
