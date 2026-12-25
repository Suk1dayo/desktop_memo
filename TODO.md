# DesktopMemo 工程规范与 TODO

> 当前版本：**`v3.13` (`3.13.0`)** · 云端地址：`https://gyer.top`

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

## 三、后续待办（Backlog）

- [ ] 将 `server_v3/test/smoke.test.js` 组 8b 中 2 字符 `t2` 密文随机碰撞断言改为更长的测试令牌（如 `t2-delete-probe`），消除偶发误报
- [ ] 移动端 App（`ios_swiftui` / 微信端）同步适配取件盒视图与 `revivedIds` 撤销协议
- [ ] 桌面端取件盒支持粘贴/拖入截图识别取件码
- [ ] 上传 `DesktopMemoSetup.exe`（`v3.13`）到 `https://gyer.top/admin` 触发旧版客户端自动升级提示
