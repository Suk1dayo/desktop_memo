# DesktopMemo 工程规范与 TODO

> 当前版本：**`v4.0` (`4.0.0` 正式版)** · 云端地址：`https://gyer.top`

## 一、标准开发流程（每次迭代必走）

1. **需求与任务拆分**：开工前更新本文件 `TODO.md`（长期/版本级）及会话 `task.md`（执行级）。
2. **代码实现**：按「后端 -> Web 前端 -> 桌面端 C#」顺序保持数据结构（`SchemaVersion = 3`、`UpdatedAtIso`、`deletedIds`、`revivedIds`）三端一致。
3. **质量门禁**：
   - **Web / Node**：`node --check` 全部改动 JS + `node --no-warnings=ExperimentalWarning server_v3/test/smoke.test.js` 全部 13 组通过。
   - **Windows 桌面端**：`build_installer.bat` 编译退出码 `0` + `DesktopMemo.exe --run-tests` 全部用例 `failed=0`（验证后清理临时报告文件）。
   - **Windows 脚本安全**：涉及 `.bat`/`.cmd`/`.ps1` 改动时运行 `check_win_scripts.py` 确认退出码 `0`。
   - **视觉与兼容性规范**：
     - `server_v3/public/*` 零 emoji，所有 `<svg>` 显式声明 `width` 与 `height`。
     - 桌面端 C# 保持 **C# 5 / .NET Framework 4.x `csc.exe`** 语法兼容（禁用 `$""`、`?.`、`nameof`、表达式体成员）。
4. **打包与发布**：
   - 服务端：`server_v3/pack_server_bundle.bat` 生成 `DesktopMemo_Server_V3_Deploy.zip`（覆盖服务器时**保留** `data/` 与 `site_profile.json`）。
   - 桌面端：发布 `DesktopMemoSetup.exe`（可上传至 `https://gyer.top/admin` 供客户端自动检测更新）。
   - Git：仅提交源码与文档（不提交 `.exe`、`.zip`、`data/`、`mobile/`、临时原型页）。

---

## 二、当前里程碑：`v3.13`

- [x] **Web 取件盒与公安备案上线**（`4240f7b`、`44a4e1b`、`41482e6`）
  - 极简拟物快递面单、触屏任意角度划开 + 双层细雾消散、AI 短信/截图提取
  - `beian.png` 官方警徽 + `京公网安备11010802051967号` 静态页脚 & `/admin` 可编辑入口
  - 秒级 `UpdatedAtIso` + `revivedIds` 墓碑复活修复撤销偶发失效，底部浮动撤销胶囊
  - 统一「待办」双视图、单行紧凑统计条、左侧滑出抽屉与一体化未登录页面
- [x] **Web `/app` 交互细节修复**
  - [x] 点击待办 / 课表 / 便签打开详情弹窗时，从被点击的卡片做 FLIP 展开与收回动画，并高亮源卡片
  - [x] 彻底锁定手机端弹窗/抽屉打开时的背景滚动（`position: fixed` + 恢复 `scrollY` + `overscroll-behavior: contain`）
  - [x] 版本号同步升级至 `v3.13`（`?v=3.13.0`）
- [x] **Windows 桌面端升级至 `v3.13.0`**
  - [x] `Models.cs`：版本号 `3.13.0`、`SchemaVersion = 3`、`UpdatedAtIso` 字段、`ParcelItem` 模型与 `ParcelSmsParser`
  - [x] `CloudSyncService.cs`：支持 `revivedIds`、`Parcels` 同步及 `POST /api/ai/extract-parcels`
  - [x] `TrayAndAppController.cs`：维护墓碑/复活集合与 `UpdatedAtIso` 时间戳，新增取件盒 CRUD 与撤销
  - [x] `StorageService.cs`：`SchemaVersion = 3` 及旧版 `data.json` 空 `Parcels` 安全初始化
  - [x] `DashboardWindow.cs`：导航扩展为 6 项（新增原生「取件盒」标签页，支持短信解析、云端 AI 识别、复制取件码、已取撤销与历史记录）
  - [x] `Tests.cs`：新增 `TestV313ParcelsAndSyncMetadata` 单元测试
- [x] **构建、回归测试与发布**
  - [x] `build_installer.bat` 编译 `DesktopMemo.exe` / `DesktopMemoServer.exe` / `DesktopMemoSetup.exe`
  - [x] `DesktopMemo.exe --self-test` 全部通过（`passed=14, failed=0`）
  - [x] `server_v3/test/smoke.test.js` 全部通过（13/13）
  - [x] 重新打包 `DesktopMemo_Server_V3_Deploy.zip` 并推送 `origin/main`

---

## 三、下一大版本：`v4.0` 桌面端人体工学与悬浮便签重构路线（方案 A · 纯原生 WPF）

> 架构决策：**保留纯原生 WPF（`.NET Framework 4.x` 单文件编译）+ 保留并重构核心「悬浮便签」**。保持 <1MB 安装包、秒开、低内存、165Hz 原生顺滑与桌面贴底壁纸模式；全面对齐 **0 Emoji + 统一矢量线稿图标 + 无边框圆角皮肤**；兼容 C# 5 语法。

### Phase 1：壳层重构与视觉系统统一（已完成 · 测试版 `v4.0-p1`）
- [x] 新建 `src/Icons.cs`：全套 49 个 WPF 矢量 `Path` 线稿图标库，全面替换主面板、悬浮便签与弹窗中的所有系统 Emoji 和硬编码电光蓝/饱和紫按钮
- [x] 拆分 4,774 行的 `DashboardWindow.cs` 为轻量壳层 + 6 个平铺 partial 模块（`DashboardWindow.Tasks.cs`、`Timetable.cs`、`Stickies.cs`、`Parcels.cs`、`Ai.cs`、`Settings.cs`）
- [x] 放弃三层顶栏，改为 **「左侧固定树状导航栏（200px，可折 58px 图标栏） + 单行 46px 极简顶栏 + 主画布」**
  - 左侧 5 项核心导航：`待办`（内置 `四象限 | 日程列表` 切换）、`每周课表`、`桌面便签`、`取件盒`、`AI 助手`；底部固定`偏好设置`、明暗主题切换、显示模式切换、云端账号头像卡（同步状态绿点）
  - 主窗口新增「在任务栏显示主窗口（支持 Alt+Tab）」开关（默认开启，关闭仅驻留托盘并紧贴壁纸）
- [x] 在 `GlassControlStyles.cs` 新增 `CreateBorderlessDialog(...)` 统一所有弹窗皮肤（含「录入取件码」窗、课程详情/编辑窗、课表设置窗、作息时间窗、调课范围窗），彻底消灭系统默认蓝白标题栏
- [x] 质量门禁：`build_installer.bat` 退出码 `0` + `DesktopMemo.exe --self-test` **`passed=15, failed=0`** + 已清理全部旧版 `DesktopMemo_prev_*.exe`

### Phase 2：核心人体工学交互升级（已完成 · `v4.0-p2`）
- [x] 合并「四象限矩阵」与「日程 & DDL」为统一 **`待办`** 视图（顶部 `四象限 | 日程列表` 切换 + 单行可点击紧凑统计小字 `待办 N · 临近/超时 N · 今日课 N · 已完成 N`）
- [x] **单击即看**：新建 `src/TaskDetailDrawer.cs` 右侧滑出详情编辑抽屉（源卡片高亮边框，象限/DDL/提醒快捷预设、备注与图片附件、修改自动保存，`Esc` 收起）
- [x] **四象限直接拖拽**：按住待办卡直接拖进 Q1–Q4（浮空卡片 + 落点边框高亮），移除 `⇄` 循环按钮
- [x] **零弹窗删除 + 统一底部浮动撤销胶囊**：删除、完成、清空已完成即时生效并支持窗口底部胶囊与 `Ctrl+Z` 撤销（复用 `revivedIds` 与 `UpdatedAtIso` 同步协议）
- [x] 卡片信息精简：左侧 3.5px 象限彩条 + 圆形勾选钮 + 1–2 行标题 + 简短 DDL + 轻量提醒/备注/附件/AI评分小图标；单象限溢出时显示「下方还有 N 项」可点击提示
- [x] 窗口快捷键：`Ctrl+N` 新建、`Ctrl+K` 搜索/跳转、`Ctrl+Z` 撤销、`Ctrl+1~5` 切视图、`Ctrl+,` 偏好设置、`Esc` 关抽屉

### Phase 3：悬浮便签体验全面升级（起家王牌）（已完成 · `v4.0-p2`）
- [x] **顶栏极简渐隐**：默认仅显示便签标题与模式小徽标，操作按钮在鼠标悬停时平滑浮现，移出时收起
- [x] **磁吸对齐**：拖动松手后自动吸附屏幕工作区边缘与其他悬浮便签边缘（10px 阈值，6px 并排间距）
- [x] **双击标题栏卷起/展开**：类似 macOS WindowShade，双击即可收成一条 44px 标题胶囊，再双击恢复原高度
- [x] **新增「取件盒」便签模式**：支持在桌面直接贴一张同步待取快递码的悬浮小便签（大号取件码点击复制 + 一键已取并支持撤销）
- [x] **任务行统一与轻编辑**：对齐左侧象限彩条与简洁元数据，单击任务直接编辑，删除零弹窗支持撤销

### Phase 4：爽感动效、桌面王牌与发布（已完成 · `v4.0` 正式版）
- [x] 修复关键体验 Bug：便签透明度 `_shadowBackdrop` 双层遮挡、全局点击卡顿（`RefreshDataViews` + 异步磁盘写入 + `Icons` 冻结几何缓存 + 移除按钮缩放风暴）、以及切主题 `RenderTargetBitmap` 卡顿/连点 Bug（替换为无状态纯矢量 GPU Wash Ripple）
- [x] 新建 `src/SlashEffectAdorner.cs`：WPF 原生硬件加速斜光划开 + 16 颗细雾粒子消散 + 高度收起动效，接入待办与取件盒（支持设置中开关 `EnableSlashAnimation`）
- [x] 新建 `src/SpotlightCaptureWindow.cs`：**Spotlight 风格全局极速召唤浮窗**（全局快捷键 `Ctrl+Alt+N` 或主窗 `Ctrl+Space` 居中呼出，自动识别快递短信入取件盒、回车速记待办、支持 `Ctrl+Enter`/贴图走 AI 提取、一键发起语音备忘）
- [x] 全量回归门禁：`build_installer.bat` 编译 `v4.0` + `DesktopMemo.exe --self-test` 全过（`17/17`） + `server_v3/test/smoke.test.js` 全过（`13/13`）
- [x] 生成并就绪 `DesktopMemoSetup.exe` (`v4.0`)

---

## 四、后续待办（Backlog）

- [ ] 将 `server_v3/test/smoke.test.js` 组 8b 中 2 字符 `t2` 密文随机碰撞断言改为更长的测试令牌（如 `t2-delete-probe`），消除偶发误报
- [ ] 移动端 App（`ios_swiftui` / 微信端）同步适配取件盒视图与 `revivedIds` 撤销协议
- [ ] 桌面端取件盒支持粘贴/拖入截图识别取件码
- [ ] 上传 `DesktopMemoSetup.exe` 到 `https://gyer.top/admin` 触发旧版客户端自动升级提示
