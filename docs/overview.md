# OpenTwainPrint 当前范围（给人看）

本文描述当前实现。文档入口见 [README.md](README.md)。业务站点对接见 [business-integration.md](business-integration.md)。命令、安装与打包见仓库根 [README](../README.md) 和 [building.md](building.md)。

## 它是什么

本机用户会话里的扫描/打印 Agent：一个 ASP.NET Core 进程同时提供

- **HTTP** `/api/v1`：发现设备、提交/查询/取消任务、下载扫描页（权威状态）
- **WebSocket** `/api/v1/events`：任务变更通知（不执行任务）
- **内置控制台**：同源静态页 [http://127.0.0.1:19876/](http://127.0.0.1:19876/)，始终可用（无桌面时的 UI / 调试入口）
- **MyGo 桌面壳**（可选）：独立进程 `desktop/OpenTwainPrint.Desktop`，用系统 WebView 打开 Agent 同源办公界面
- **纯 TS SDK** `@open-twain-print/sdk`：给业务站点用，不含 Mock 调试接口

默认只监听环回 `http://127.0.0.1:19876`。浏览器关控制台后，已提交任务仍由本机进程执行。本仓库原创代码为 Apache-2.0，第三方与 LGPL 替换见仓库根目录 `LICENSE`、`NOTICE`、`THIRD-PARTY-NOTICES.md`。

两种用法同一套 Agent：办公室 / 教室当普通扫描打印客户端；教育 Web 用 SDK 把现有复合机做成批阅一体机（扫原卷、痕迹 PDF 原尺寸套印）。本服务 **不做** OCR、批阅、试卷对应、业务编排——这些留在业务站。人确认纸张就位后再调扫描或上传痕迹 PDF。

## 运行形态

GUI 与 headless 是**同一 Agent** 的两种一等公民模式，不是两套扫打引擎。完整包带 `desktop/`；另打一份 **headless 包**（无 `desktop/`）给只要浏览器 / SDK 的机器。

| 形态 | 什么 | 不是什么 |
| --- | --- | --- |
| **Agent** | 环回 HTTP/WS + 任务引擎 | 不是系统服务 |
| **完整包** | Windows setup/zip 与各平台 zip 含 `desktop/` | 不是必须开窗口才能扫打 |
| **GUI** | Agent 拉起 MyGo 桌面壳（WebView） | 不是另一个扫打引擎 |
| **Headless** | 不拉窗口：headless 包、`OTP_HEADLESS=1`、完整包向导勾选 / `-Headless` / `--headless`、无 `desktop/`、非交互、Linux 无 `DISPLAY` | ≠ Windows 服务 / Session 0；TWAIN/打印仍要用户交互会话 |
| **浏览器控制台** | [http://127.0.0.1:19876/](http://127.0.0.1:19876/) 始终可用 | 不和桌面壳抢「主界面」 |

关 GUI 窗口 **不** 停 Agent 任务。有 `desktop/` 时 Agent 用实际 loopback `--agent-url` 与 `--parent-pid` 拉起桌面进程。

## 平台

| 平台 | 扫描 | 打印 | 状态 |
| --- | --- | --- | --- |
| Windows x64 | NAPS2：TWAIN / WIA / eSCL | 系统队列 PDF 静默打印（PDFium 300 DPI），真实纸盒 | 产品路径；学校签收仍须 Win10 x64 真机。桌面壳需 **WebView2**；实务最低常按 **Win10 1809+ x64** 规划，浏览器/headless 不依赖桌面壳 |
| macOS Apple Silicon（arm64） | NAPS2：eSCL（AirScan） | CUPS `lp` 静默下发 PDF，解析 InputSlot 等 | 产品路径；不能替代 Win10 签收 |
| Linux | 扫描后端抛 `PlatformNotSupportedException` | 无产品打印适配 | 可打 Agent+桌面 zip（仅 Mock / HTTP）；真机驱动非范围 |
| 任意（含无硬件） | Mock：`mock-01` / `mock-scanner` / `mock-printer` | 同上 | 仅 Development / `OTP_MOCK=1`；安装包默认隐藏；不可当签收 |

Windows 虚拟队列（`FILE:`、OneNote 等）`discoveryOnly: true`，只能看纸型，不能提交打印。打印 `completed` 表示已进入系统队列或 `lp` 成功，**不保证已经出纸**。

## 访问控制

仅环回；`Host` 必须匹配监听端口。跨站请求默认回显 `Origin` CORS，并响应 Private Network Access 预检。任务靠 `Idempotency-Key` 与落盘状态机，本机进程内可见。

HTTPS 业务站通常需要本机 Agent 也开 HTTPS（混合内容）。证书与 CSP 见业务接入文档。

不要从 URL、查询参数或 `postMessage` 动态读取 Agent 地址。SDK 只接受环回 `http(s)://127.0.0.1` / `localhost` / `[::1]`。

## 任务语义

状态：`accepted` → `running` → `completed` | `cancelled` | `failed`；打印可 `paused`（如缺纸）后 `resume`；进程崩溃或结果不明为 `unknown`，**禁止据此自动重印**。

- 扫描：`POST` JSON，页落盘后 `GET` 下载 JPEG。
- 打印：multipart `metadata` + `pdf`（默认上限 10 MiB）。Windows 侧另有页数/竖版/页尺寸约束，见业务接入文档。
- 同键同体复用同一 `jobId`；同键异体 `409 idempotency.conflict`。
- 终态任务默认保留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。数据目录默认 Windows `%LOCALAPPDATA%\OpenTwainPrint`、macOS `$HOME/.local/share/OpenTwainPrint`（`OTP_DATA_DIR` 可覆盖）。

事件仅通知。漏事件或重连后以 HTTP 快照 + `revision` / `pageId` 为准。

## 仓库结构

| 路径 | 职责 |
| --- | --- |
| `src/OpenTwainPrint.Agent` | HTTP/WS 入口、中间件、控制台静态资源、Windows 桌面壳 |
| `src/OpenTwainPrint.Core` | 任务引擎、SQLite、Win/Mac/Mock 适配器 |
| `packages/sdk` | 对外 TS SDK |
| `apps/console` | SolidJS 控制台（构建进 Agent `wwwroot`） |
| `tests/` | Core 单测与 Playwright e2e |
| `tools/` | Win/Mac 打包与登录自启 |
| `docs/example/` | 业务站最小示例 |

## 发布与验收缺口

工程上已有 Windows / macOS 打包、登录自启、CI、`Release` 工作流与应用内检查更新。仓库 **尚未打 `v*` 标签**；没有 GitHub Release 时「检查更新」只会提示还没有正式发行包。发版记得推 `v*`，见 [building.md](building.md#打-v-release应用内升级的前提)。设计 P0（Win10 x64 真机：清洁安装、ADF、套印公差、休眠、卡纸）仍须现场记录，Mock 与 CI 不能签收。P1 托盘 / Windows 桌面壳（关窗口藏托盘、托盘退出才停进程）**进行中**；日志导出、容量告警仍未做。macOS 原生窗口未做（Agent 仍提供浏览器控制台）。
