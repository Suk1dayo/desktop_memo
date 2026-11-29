# DesktopMemo

轻量、原生、Claude / Notion / Linear 极简扁平风格的 **跨端日程、四象限待办与课表备忘录**。

**V3beta1** 已 **内置官方云端服务**，包含 Windows WPF 桌面端、在线网页工作台与 iPhone/iPad 原生 SwiftUI 客户端 —— 下载后只需用邮箱账号登录即可三端自动同步，**无需用户自行搭建或配置服务器**。

![status](https://img.shields.io/badge/release-v3beta%20(V3beta1)-C96442)
![platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20%C2%B7%20iOS%2017%2B%20%C2%B7%20Web-lightgrey)
![lang](https://img.shields.io/badge/C%23%20%2B%20SwiftUI-.NET%20Framework%204.x%20%2B%20Swift-239120)

---

## 下载与在线入口

直接前往本仓库右侧 **Releases**（`V3Beta1`）下载对应客户端：

| 端 / 文件 | 说明 |
| --- | --- |
| `DesktopMemoSetup.exe` | **Windows 推荐** · 图形化安装向导（界面显示当前版本 `V3beta1`，支持程序路径与数据路径解耦、覆盖升级不丢记录） |
| `DesktopMemo.exe` | Windows 便携绿色版桌面端，双击即可使用 |
| `DesktopMemo-iOS-unsigned.ipa` | **iPhone / iPad 原生客户端（SwiftUI）** · 无需 \$99 苹果开发者账号，使用 Sideloadly / SideStore 免费自签安装，详见 [iOS 安装说明](ios_swiftui/README_SIDELOAD.md) |
| 官方网页端 & 在线工作台 | 浏览器直接访问 [http://62.234.140.206](http://62.234.140.206)（在线工作台 `/app`），免安装、登录即用 |

---

## 快速开始（零配置）

1. **注册账号**：打开官方网页 [http://62.234.140.206](http://62.234.140.206)（或在桌面端 / iOS 登录页点击「前往官网注册账号」），完成邮箱验证注册；
2. **登录即同步**：
   - **Windows 桌面端**：运行 `DesktopMemoSetup.exe` 安装后启动（或直接双击便携版 `DesktopMemo.exe`），点击界面**左上角账号入口**输入邮箱与密码即可登录同步；不登录也可纯离线把所有日程与课表保存在本机；
   - **iOS / iPadOS 端**：安装 `.ipa` 后直接输入邮箱与密码登录即可与电脑端、网页端保持双向同步；
   - **网页工作台**：浏览器访问 [http://62.234.140.206/app](http://62.234.140.206/app)，随时在任意设备查看和编辑四象限、日程、课表与便签。

---

## 功能亮点 (V3beta1)

### 内置官方云端同步 & 跨端协作
- **零配置内置连接**：Windows 桌面端、iOS 原生 SwiftUI 客户端与在线工作台均已内置官方云端服务（`http://62.234.140.206`），用户无需填写任何服务器地址或端口。
- **三端实时双向同步**：支持任务四象限、截止时间（DDL）、课表排期、桌面便签与图片附件跨端合并，配合删除墓碑机制（`deletedIds`）防止多端同步时已删条目“复活”。
- **云端安全配置 & 自动更新检测**：你的 AI API Key 与偏好设置可通过 AES-256-GCM 加密保存在云端个人空间并在换机后自动拉取；Windows 端内置版本检测与更新提示。

### MIS 课程表、免 AI 直读与拖拽调课
- 桌面端设置页可开启「**接入学校 MIS 课程表**」，支持通过独立多标签浏览器窗口登录后一键直读课表结构与左侧作息时间（兼容高校常见教务及北交大 7 大节、`div` 拼格、逗号/单双周课程，并支持 `.ics` / `.html` 导入与截图识图兜底）。
- 顶栏集成「**课程表**」左侧时间轴周视图、四象限顶部「今日课程」联动，并可贴出**今日课表独立便签**；iOS 端同步展示教学周、单双周课程及今日课程卡片。
- 支持独立「**课表设置**」（自定义每天 4–16 节、周末列、行高密度、卡片信息与作息时间）、左键按住课程卡抬起跟随拖拽调课（贴近上下边缘自动滚动，支持单周临时调课或全局调课）以及右键课程/网格快捷设置菜单。
- 将学期教学周与公历日期双向对齐：发给 AI 的排序/提取上下文会自动带上当前第 X 周及近期周历，提到“第14周周三”等表述会自动校准到对应公历日期。

### 语音快捷备忘 & 自定义全局快捷键
- 桌面端设置页支持点击录制并修改 5 组全局快捷键（支持 `Ctrl/Alt/Shift/Win` 组合键、`Enter` 保存、`Esc` 取消、冲突检测与恢复默认）。
- 支持使用全局快捷键（默认 `Ctrl+Alt+V`）启动原生麦克风录音，悬浮窗提供 **19 柱实时动态声波反馈**，通过 DeepSeek 官方语音接口（`/v1/tools/asr`）转写并提取日程；可选「点按两次发送」或「长按松手直接发送」，默认直落待办并支持一键撤回。

### 极简扁平主题与流畅滑块
- 桌面端内置 6 套高质感克制扁平主题：**Claude 暖杏极简**（默认）、**Notion 纯净白**、**Linear 深空暗黑**、**Nord 静谧灰蓝**、**青岚护眼浅绿**、**莫兰迪暖灰粉**，支持 60%–100% 窗口不透明度调节。
- iOS 原生 SwiftUI 端与网页 `/app` 工作台统一采用 Claude 暖色编辑室设计语言，支持「**跟随系统 / 浅色 / 深色**」三态切换。

### AI 识图提取、四象限智能排序与图片附件
- 桌面端、网页工作台与 iOS 客户端均支持文本与通知截图（粘贴 `Ctrl+V` / 手机相册与剪贴板图片）智能提取待办事项并自动归类四象限与 DDL。
- 支持在任务中附加与预览图片附件（压缩后跨端同步），并配备 DDL 倒计时、桌面弹窗提醒、8 秒撤销条（Undo）、系统托盘菜单与开机自启。

### 原生边角缩放 & 路径解耦安装包
- 桌面端主窗口与独立便签支持 Windows 原生四边与四角拖拽调整大小并自动记忆；独立便签右上角提供一级 `—` 隐藏按钮。
- 单文件图形化安装包 `DesktopMemoSetup.exe` 在安装向导界面直接显示当前安装版本号（如 `V3beta1`），支持程序目录与数据目录解耦，覆盖升级不会丢失本地任务记录。

---

## 从源码编译（开发者）

依赖：Windows 10/11 自带的 .NET Framework 4.x（`csc.exe`），**无需安装 Visual Studio**。

```bat
build.bat
:: 生成桌面端 + 图形化单文件安装包 DesktopMemoSetup.exe：
build_installer.bat
```

脚本会产出：

| 产物 | 说明 |
| --- | --- |
| `DesktopMemo.exe` | WPF 桌面端（`/target:winexe`，纯 C# 单文件绿色可执行程序） |
| `DesktopMemoSetup.exe` | 图形化安装包 & 卸载器（内置打包后的最新桌面端程序） |

*(iOS 原生端由仓库 `.github/workflows/build-ios-ipa.yml` 在 GitHub Actions `macos-latest` 环境中通过 XcodeGen 自动构建未签名 `.ipa`。)*

---

## 目录结构

```
desktop_memo/
├── src/                        # Windows 桌面端源码（WPF，C#）
│   ├── Program.cs              # 入口
│   ├── BuildConfig.cs          # 打包期注入的内置云端服务地址常量
│   ├── DashboardWindow.cs      # 大面板主界面与设置页
│   ├── StickyNoteWindow.cs     # 独立便签窗口
│   ├── CloudAccountDialog.cs   # 云端账号登录与同步弹窗
│   ├── CloudSyncService.cs     # 云端认证、双向合并与版本更新检测
│   ├── UpdatePromptWindow.cs   # 客户端更新提示与 SHA-256 校验安装窗口
│   ├── TaskEditDialog.cs       # 任务编辑弹窗（含图片附件）
│   ├── ChatExtractDialog.cs    # AI 识图 / 聊天记录导入提取弹窗
│   ├── ImageAttachmentHelper.cs# 图片压缩、剪贴板读取与全屏预览
│   ├── WeChatExportImportService.cs # 通用聊天导出(.md/.jsonl/.txt)与配图导入
│   ├── TrayAndAppController.cs # 托盘、热键、窗口与自动同步调度
│   ├── ThemeService.cs         # 6 套主题与尺度度量
│   ├── GlassControlStyles.cs   # 扁平控件样式
│   ├── VoiceAudioRecorder.cs   # 原生 16kHz PCM WAV 录音
│   ├── VoiceMemoOverlayWindow.cs # 语音记录悬浮提示条
│   ├── TimetableService.cs     # MIS 浏览器连接 / CDP 读取 / .ics 解析
│   ├── MisImportDialog.cs      # MIS 课表导入与校历周数设置弹窗
│   ├── SpringAnimationHelper.cs# 弹簧动效
│   ├── ReminderService.cs      # DDL 提醒调度
│   ├── ReminderToastWindow.cs  # 提醒弹窗
│   ├── UndoToastWindow.cs      # 撤销提示
│   ├── AiSortService.cs        # AI 排序 / 多模态识图提取
│   ├── StorageService.cs       # 本地与独立配置路径持久化
│   ├── Models.cs               # 数据模型与版本号
│   ├── Win32Native.cs          # 贴桌面 / 原生边角缩放 / 快捷方式原生调用
│   ├── Tests.cs                # 内置自检
│   ├── app.manifest            # DPI 感知与 UAC 声明
│   └── app.ico
├── installer_src/
│   └── InstallerProgram.cs     # 单文件 WPF 安装向导与卸载器
├── ios_swiftui/                # iPhone / iPad 原生 SwiftUI 客户端源码
│   ├── Sources/                # SwiftUI 视图、状态存储、Keychain 与网络层
│   ├── Resources/              # Info.plist（内置云端地址）与图标资源
│   ├── project.yml             # XcodeGen 工程描述文件
│   └── README_SIDELOAD.md      # GitHub 下载 / 自签安装教程
├── server_v3/                  # 官方云端服务与网页工作台（Node.js + SQLite）
├── tools/
│   └── DataVault.ps1           # 本地 data/ 加密备份保险箱（AES-256 + HMAC）
├── build.bat                   # 编译桌面端
├── build_installer.bat         # 编译并打包单文件图形化安装包 DesktopMemoSetup.exe
└── README.md
```

---

## 数据与安全

- Windows 本地运行期任务、课表与配置分别保存在你的数据目录 `data/data.json` 与 `data/config.json`（已默认被 `.gitignore` 排除）。
- 云端账号的 AI API Key 在服务端使用 AES-256-GCM 加密保存，桌面端、网页端与 iOS 端随时支持退出登录或永久注销账号及清理云端数据。

### 本地离线加密备份（DataVault）

如需对本地 `data/` 目录做离线加密备份后再存放网盘，可使用 `tools/DataVault.ps1`：

```powershell
# 口令模式：AES-256-CBC + PBKDF2-SHA256(200k) + HMAC-SHA256，跨设备可还原
.\tools\DataVault.ps1 lock -Passphrase "你的长口令"

# 本机模式：DPAPI 绑定当前 Windows 用户，不用记口令，但换机/换用户无法解密
.\tools\DataVault.ps1 lock -Dpapi

# 查看已有保险箱
.\tools\DataVault.ps1 list

# 还原
.\tools\DataVault.ps1 unlock -VaultFile .\vault\xxx.vault -Passphrase "你的长口令" -OutDir .\restore
```

- 采用 **Encrypt-then-MAC**，生成后自动回读校验 SHA-256；`vault/` 与 `restore/` 默认均已忽略，避免敏感信息误入公开仓库。

---

## 许可证

MIT License
