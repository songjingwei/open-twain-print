# OpenTwainPrint

本仓库当前为 **本地模拟版（Mock）**：在环回地址提供 HTTP API、WebSocket 事件与模拟设备 `mock-01`，用于本机联调扫描/打印任务流程。控制台静态资源由 Agent 同源托管（`pnpm build` 输出到 `src/OpenTwainPrint.Agent/wwwroot`，该目录不入库）。

> **数据与隐私**：打印上传的 **PDF 与扫描页仅保存在本机** 数据目录（见 `OTP_DATA_DIR`）。请勿使用真实学生个人信息、试卷原件或其它敏感生产数据做联调。

## 本地模拟版已实现

- 固定监听 `http://127.0.0.1:19876`（仅环回，不对外网暴露）
- REST 基路径 `/api/v1`：`health` / `version`、设备与能力、扫描/打印任务、扫描页下载
- 模拟设备与能力；扫描支持 `mockPages`（1–50）、`jpegQuality`
- 上传限制 **10 MiB**；错误体 `{ error: { code, message } }`
- 除 `GET /health`、`GET /version` 与同源 `WS /api/v1/events` 握手外，API 需 `X-OTP-Console: 1`
- 校验环回 `Host`；有 `Origin` 时必须同源；**WebSocket 必须携带非空且同源的 `Origin`**；未启用 CORS
- `POST /auth/ws-ticket` 一次性短票；`WS /api/v1/events` 首帧 `{ ticket }`，`ready` 后推送任务事件，`ping` / `pong`
- WebSocket 断开不影响已在执行的任务；事件推送不阻塞设备队列
- 数据目录：`OTP_DATA_DIR`（未设置时为系统本机应用数据下的 `OpenTwainPrint`），含 SQLite 与任务文件（含打印 PDF 副本）

## 尚未实现

- 真实 TWAIN / eSCL / IPP 与 Windows 真机验收
- 跨站配对、`Authorization: Bearer`、生产级安全与安装分发

详见 `docs/technical-design.md`。

## 环境要求

- **Node.js 22+**（前端控制台与 SDK 构建；仓库经 mise 管理 **pnpm 10.28.2**）
- **.NET SDK 10.0.405**（`global.json` + `mise.toml` 中的 `dotnet`）

## 工具链（mise）

```bash
cd /path/to/open-twain-print
mise trust
mise install
```

在共享 `DOTNET_ROOT` 下由根目录 **global.json** 锁定 SDK 版本（`rollForward: disable`）。日常命令建议：

```bash
mise exec -- dotnet ...
mise exec -- pnpm ...
```

## 开发与运行

```bash
mise exec -- pnpm install
mise exec -- pnpm build
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
```

浏览器打开 **http://127.0.0.1:19876/**（需先 `pnpm build`）。

可选：`OTP_DATA_DIR` 指定本机数据根目录。

## 测试

```bash
mise exec -- dotnet test OpenTwainPrint.slnx
mise exec -- pnpm test
```

## 发布（Windows x64 示例）

```bash
mise exec -- pnpm build
mise exec -- dotnet publish src/OpenTwainPrint.Agent -c Release -r win-x64 --self-contained
```

---

**联调提示**：受保护 API 带 `X-OTP-Console: 1`；先 `POST /api/v1/auth/ws-ticket`，再连 `WS /api/v1/events`（**同源且非空 `Origin`**），首条消息提交 `ticket`；创建任务带 `Idempotency-Key`。
