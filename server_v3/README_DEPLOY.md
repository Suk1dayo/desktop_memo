# DesktopMemo v3.0 云端服务一键部署与管理指南（Windows Server）

所有可由人工修改的网站、备案、管理员邮箱与 SMTP 发信配置均集中在 **`server_v3/site_profile.json`**（可直接文本编辑，也可在 `/admin` 后台界面实时修改保存）。随机生成的安全密钥单独存放在 `server_v3/data/runtime_secrets.json`。

---

## 一、快速打包并一键部署到 Windows Server

1. 本地仓库运行 `server_v3\pack_server_bundle.bat`，会在根目录生成 **`DesktopMemo_Server_V3_Deploy.zip`**（自动剔除本地数据库和密钥）。
2. 将 zip 复制并解压到你的 Windows Server（例如 `C:\Services\desktop_memo\server_v3`）。
3. 确保服务器已安装 **Node.js 24 LTS**（或 >= 22.13）。
4. 双击或以管理员身份运行 **`server_v3\deploy_oneclick.bat`**：
   - 按向导输入端口（默认 `8780`）、你的管理员邮箱、公网域名与备案号；
   - 自动写入 `site_profile.json`、放行防火墙、注册 `DesktopMemoCloudV3` 开机自启后台任务并完成 `/api/health` 连通检查。

> 若需免交互静默部署：
> `powershell -ExecutionPolicy Bypass -File .\deploy\install_windows_server.ps1 -NonInteractive -Port 8780 -AdminEmail "你的邮箱@qq.com" -PublicBaseUrl "https://你的域名" -ReviewMode`

---

## 二、管理员后台（`/admin`）与普通界面无缝切换

1. 在 `site_profile.json` 的 `admin.emails` 中填入你自己的邮箱（或在部署向导中填写）。
2. 在官网首页用该邮箱正常注册并登录后，顶栏会自动出现 **「管理后台」** 按钮（不影响日常当作普通用户使用）。
3. 进入 `/admin` 后会要求**二级安全校验**（重新输入密码 + 可选邮箱验证码），验证通过后下发短时效 `SameSite=Strict` + `X-Admin-CSRF` 保护会话，并记录全量安全审计日志。
4. 在后台可直接：
   - **上传新版客户端安装包（最高 100MB）**、填写新版本号（如 `V3beta2` / `3.0.0`）与更新日志；客户端开启后自动或手动检查都会立即弹出更新提醒框并显示该 Changelog；
   - **可视化修改 `site_profile.json`**：随时切换 `reviewMode`（备案审核纯展示模式）、填写真实 ICP/公安备案号、配置 SMTP 邮箱授权码。

---

## 三、HTTPS 域名反代参考（推荐 Caddy 一键开启）

- **一键启用 Caddy HTTPS（Windows Server 推荐）**：
  1. 先到云服务器控制台（如腾讯云安全组）放行入站 **TCP 80** 与 **TCP 443**；
  2. 右键「以管理员身份运行」`server_v3\deploy\enable_https_caddy.bat`，按提示确认域名（默认 `gyer.top`）与通知邮箱，脚本会自动把 Node 服务切换到 `127.0.0.1:8780`、下载安装 Caddy、申请并永久自动续期免费 HTTPS 证书，同时配置防火墙与开机自启；
  3. 如需改用已下载的手动 Nginx 证书（`*.pem` + `*.key`），可在向导提示输入手动证书路径，或命令行传入 `-CertFile` 与 `-KeyFile`。
- **Caddy 手动配置参考**：[deploy/Caddyfile.example](deploy/Caddyfile.example)（已预留 110MB 安装包上传限制）。
- **Nginx**：参考 [deploy/nginx.conf.example](deploy/nginx.conf.example)（如需上传大安装包，将 `client_max_body_size` 设为 `110M`）。
