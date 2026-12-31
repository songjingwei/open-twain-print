# OpenTwainPrint 架构与支持范围

本文描述当前实现。文档入口见 [README.md](README.md)。业务站点对接见 [business-integration.md](business-integration.md)。命令、安装与打包见仓库根 [README](../README.md) 和 [building.md](building.md)。

## 它是什么

本机用户会话里的扫描/打印 Agent：一个 ASP.NET Core 进程同时提供

- **HTTP** `/api/v1`：发现设备、提交/查询/取消任务、下载扫描页（权威状态）
- **WebSocket** `/api/v1/events`：任务变更通知（不执行任务）
- **内置控制台**：同源静态页 [http://127.0.0.1:19876/](http://127.0.0.1:19876/)，始终可用（无桌面时的 UI / 调试入口）
- **MyGo 桌面客户端**（可选）在独立进程中通过系统 WebView 打开 Agent 同源办公界面，原生窗口处理更新和 WebView 缺失提示。
- **纯 TS SDK** `@open-twain-print/sdk`：给业务站点用，不含 Mock 调试接口

默认只监听环回 `http://127.0.0.1:19876`。浏览器关控制台后，已提交任务仍由本机进程执行。本仓库原创代码为 Apache-2.0，第三方与 LGPL 替换见仓库根目录 `LICENSE`、`NOTICE`、`THIRD-PARTY-NOTICES.md`。

两种用法同一套 Agent：办公室 / 教室当普通扫描打印客户端；教育 Web 用 SDK 把现有复合机做成批阅一体机（扫原卷、痕迹 PDF 原尺寸套印）。本服务 **不做** OCR、批阅、试卷对应、业务编排——这些留在业务站。人确认纸张就位后再调扫描或上传痕迹 PDF。

## 运行形态

完整包和 Headless 共用扫描打印引擎。启动方式取决于安装包。

| 安装方式 | 启动顺序 |
| --- | --- |
| Windows 完整包、含 `desktop/` 的目录版 | Agent 开始监听后，传递 `--agent-url` 和 `--parent-pid` 启动 MyGo。 |
| macOS 拖拽版（v0.1.1 起） | MyGo 先检查本机服务，必要时将内置 Agent 部署到 `~/Library/Application Support/OpenTwainPrint/agent/` 并启动，服务就绪后打开办公界面。 |
| Headless 包或直接以 `OTP_HEADLESS=1` 运行 Agent | 仅启动 Agent，浏览器和 SDK 都可连接。真机驱动仍需交互用户会话。 |

关窗或从托盘退出桌面进程后，已提交的作业由 Agent 继续处理。

## 平台

| 平台 | 扫描 | 打印 | 状态 |
| --- | --- | --- | --- |
| Windows x64 | NAPS2：TWAIN / WIA / eSCL | 系统队列 PDF 静默打印（PDFium 300 DPI），真实纸盒 | 产品路径；学校签收仍须 Win10 x64 真机。桌面壳需 **WebView2**；实务最低常按 **Win10 1809+ x64** 规划，浏览器/headless 不依赖桌面壳 |
| macOS Apple Silicon（arm64） | NAPS2：eSCL（AirScan） | CUPS `lp` 静默下发 PDF，解析 InputSlot 等 | 产品路径；不能替代 Win10 签收 |
| Linux | 扫描后端抛 `PlatformNotSupportedException` | 无产品打印适配 | 可打 Agent+桌面 zip（仅 Mock / HTTP）；真机驱动非范围 |
| 任意（含无硬件） | Mock：`mock-01` / `mock-scanner` / `mock-printer` | 同上 | 仅 Development / `OTP_MOCK=1`；安装包默认隐藏；不可当签收 |

### 网络打印（未发布）

Windows 和 macOS 的 Agent 会并行查找系统队列与 Bonjour 发布的 IPP/IPPS 服务，合并手动保存的地址。直印前重新读取能力、核对设备标识并执行 `Validate-Job`。同一地址的 eSCL 和可直印设备一一对应时，通过 `relatedDeviceId` 关联，两者保留独立的 `deviceId`。详见[发现条件](faq.md#没有安装系统打印机能直接打印吗)和[接入说明](business-integration.md#局域网打印机直印未发布)。

Windows 虚拟队列和不满足直印条件的网络设备可能标记为 `discoveryOnly: true`，不能提交作业。打印 `completed` 表示队列或设备已接受任务，**不保证已经出纸**。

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
| `src/OpenTwainPrint.Agent` | HTTP/WS 入口、中间件、控制台静态资源、目录版桌面进程启动 |
| `src/desktop` | MyGo 客户端、托盘、桌面更新及 macOS 拖拽版 Agent 部署 |
| `src/OpenTwainPrint.Client` | .NET HTTP/WS 客户端 |
| `src/OpenTwainPrint.Core` | 任务引擎、SQLite、Win/Mac/Mock 适配器 |
| `packages/sdk` | 对外 TS SDK |
| `apps/console` | SolidJS 控制台（构建进 Agent `wwwroot`） |
| `tests/` | Core 单测与 Playwright e2e |
| `tools/` | 三平台打包、发行清单、安装检查和登录自启 |
| `docs/example/` | 业务站最小示例 |

## 发布与验收缺口

[v0.1.1](https://github.com/songjingwei/open-twain-print/releases/tag/v0.1.1) 已发布，包含签名并公证的 Apple Silicon 拖拽安装包。Agent 和 Desktop 使用独立的[发行与更新流程](building.md#桌面客户端独立更新)。

网络直印已通过模拟 IPP 服务测试，真实机型的发现、纸盒映射、双面和出纸仍待验证。Win10 x64 学校现场还需记录清洁安装、ADF、套印公差、休眠与卡纸恢复结果。
