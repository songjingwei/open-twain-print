# OpenTwainPrint 当前范围（给人看）

本文描述当前实现。业务站点对接见 [business-integration.md](business-integration.md)。命令与安装见 [README](../README.md)。

## 它是什么

本机用户会话里的扫描/打印 Agent：一个 ASP.NET Core 进程同时提供

- **HTTP** `/api/v1`：发现设备、提交/查询/取消任务、下载扫描页（权威状态）
- **WebSocket** `/api/v1/events`：任务变更通知（不执行任务）
- **内置控制台**：同源静态页，默认 [http://127.0.0.1:19876/](http://127.0.0.1:19876/)
- **Avalonia 桌面**：独立进程 `desktop/OpenTwainPrint.Desktop`，只通过 HTTP/WebSocket（`OpenTwainPrint.Client`）访问 Agent。Agent 启动后用实际 loopback `--agent-url` 与 `--parent-pid` 拉起；无桌面文件、`OTP_HEADLESS=1`、非交互或 Linux 无 `DISPLAY` 时只提供服务。关桌面窗口**不**停 Agent 任务。浏览器控制台仍可用。
- **纯 TS SDK** `@open-twain-print/sdk`：给业务站点用，不含 Mock 调试接口

默认只监听环回 `http://127.0.0.1:19876`。浏览器关控制台后，已提交任务仍由本机进程执行。

本服务 **不做** OCR、批阅、试卷对应、业务编排。教育站在人确认纸张就位后再调扫描或上传痕迹 PDF 套印。

## 平台

| 平台 | 扫描 | 打印 | 状态 |
| --- | --- | --- | --- |
| Windows x64 | NAPS2：TWAIN / WIA / eSCL | 系统队列 PDF 静默打印（PDFium 300 DPI），真实纸盒 | 产品路径；学校签收仍须 Win10 x64 真机 |
| macOS arm64 / x64 | NAPS2：eSCL（AirScan） | CUPS `lp` 静默下发 PDF，解析 InputSlot 等 | 产品路径；不能替代 Win10 签收 |
| Linux | 扫描后端抛 `PlatformNotSupportedException` | 无产品打印适配 | 可打 Agent+桌面 zip（仅 Mock / HTTP）；真机驱动非范围 |
| 任意（含无硬件） | Mock：`mock-01` / `mock-scanner` / `mock-printer` | 同上 | 联调，不可当签收 |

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
- 终态任务默认保留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。数据目录默认 `%LOCALAPPDATA%/OpenTwainPrint` 或 macOS 对等位置（`OTP_DATA_DIR`）。

事件仅通知。漏事件或重连后以 HTTP 快照 + `revision` / `pageId` 为准。

## 仓库结构

| 路径 | 职责 |
| --- | --- |
| `src/OpenTwainPrint.Agent` | HTTP/WS 入口、中间件、控制台静态资源 |
| `src/OpenTwainPrint.Core` | 任务引擎、SQLite、Win/Mac/Mock 适配器 |
| `packages/sdk` | 对外 TS SDK |
| `apps/console` | SolidJS 控制台（构建进 Agent `wwwroot`） |
| `tests/` | Core 单测与 Playwright e2e |
| `tools/` | Win/Mac 打包与登录自启 |
| `docs/example/` | 业务站最小示例 |

## 发布与验收缺口

工程上已有 Windows / macOS 打包、登录自启、CI 与 `Release` 工作流。仓库 **尚未打 `v*` 标签**。设计 P0（Win10 x64 真机：清洁安装、ADF、套印公差、休眠、卡纸）仍须现场记录，Mock 与 CI 不能签收。P1（托盘、日志导出、容量告警）未做。
