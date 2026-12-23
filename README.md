# OpenTwainPrint

本仓库当前为 **本地模拟版（Mock）**：在环回地址提供 HTTP API、WebSocket 事件与模拟设备 `mock-01`，用于本机联调扫描/打印任务流程。控制台静态资源由 Agent 同源托管（`pnpm build` 输出到 `src/OpenTwainPrint.Agent/wwwroot`，该目录不入库）。

> **数据与隐私**：打印上传的 **PDF 与扫描页仅保存在本机** 数据目录（见 `OTP_DATA_DIR`）。请勿使用真实学生个人信息、试卷原件或其它敏感生产数据做联调。

## 本地模拟版已实现

- 固定监听 `http://127.0.0.1:19876`（仅环回，不对外网暴露）
- REST 基路径 `/api/v1`：`health` / `version`、设备与能力、扫描/打印任务、扫描页下载；打印幂等查询 `POST /api/v1/print/jobs/lookup`（**无请求体**，`Idempotency-Key` 头，200 返回已有打印 Job，`404` + `job.notFound`；仅查询，不创建或唤醒任务）
- 模拟设备与能力；扫描支持 `mockPages`（1–50）、`jpegQuality`、模拟故障场景（`mockScenario` / `mockFaultPage`）；打印支持模拟 `offline` / 缺纸暂停 `outOfPaper` / 结果未知 `unknown`，缺纸可通过 `POST /api/v1/print/jobs/{jobId}/resume` 在同一任务上继续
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

**Agent 集成测试**（`tests/OpenTwainPrint.Agent.Integration`）：在子进程中启动已编译的 `OpenTwainPrint.Agent.dll`（**不占用**你本机默认的 `19876`；通过 `Kestrel__Endpoints__Http__Url=http://127.0.0.1:0` 绑定随机环回端口，并从日志 `Now listening on` 读取实际地址）。每个用例使用独立临时 `OTP_DATA_DIR`（仅含 Mock 数据）。`dotnet test` 会先构建 Agent 并将 `dll` / `deps.json` / `runtimeconfig.json` 复制到测试输出目录。覆盖：50 页扫描 WS 断连后 HTTP 页清单与下载、卡纸前页可读、打印同键复用与冲突、响应丢失后 `lookup` + 同键重试、`lookup` API、暂停打印强杀重启后 `unknown` 且不可 `resume`。

仅跑集成项目：

```bash
mise exec -- dotnet test tests/OpenTwainPrint.Agent.Integration/OpenTwainPrint.Agent.Integration.csproj
```

## 控制台：打印核对与同键重试

提交打印若**响应丢失**或出现**不确定是否已受理**（如 5xx、网络中断），控制台应**保留**本次的 `Idempotency-Key`、PDF 与参数，**不要**每次点击换新 key 盲目再次提交。可先调用 `lookupPrint(key)`（对应 `POST /api/v1/print/jobs/lookup`）核对是否已有任务；若仍不确定，在 UI 上提供**同键原请求重试**与人工确认后再解除“待核对”状态。`404 job.notFound` **不能**推断打印机未出纸；任务已是 `unknown` 时需警示且**勿**自动重打。

**刷新页面**：`sessionStorage` 仅保留**待核对的幂等键**（不存 PDF）；刷新后仍可用 `lookup` 查询原任务，**不会**自动发起新的打印。

## 发布（Windows x64 示例）

```bash
mise exec -- pnpm build
mise exec -- dotnet publish src/OpenTwainPrint.Agent -c Release -r win-x64 --self-contained
```

---

**联调提示**：受保护 API 带 `X-OTP-Console: 1`；先 `POST /api/v1/auth/ws-ticket`，再连 `WS /api/v1/events`（**同源且非空 `Origin`**），首条消息提交 `ticket`；创建任务带 `Idempotency-Key`。

## 模拟故障场景（Mock，SDK / API）

仅 mock 设备接受模拟参数；单任务生效，不改设备全局配置。`capabilities.mockScanScenarios` / `mockPrintScenarios` 为场景列表（含 `normal`、`busy` 等）。

**字段映射**：SDK 的 `deviceId` 在 `scan` / `print` **入参对象上**；HTTP 为请求体 **`deviceId` 顶层**字段（扫描 JSON、打印 `metadata` JSON），**不在** `options` 内。`mockScenario`、`mockFaultPage`、`mockPages` 等在 `options` 内。

| 场景 | 扫描 / 打印预期 |
|------|----------------|
| `busy` | 提交 **409** `device.busy`，不落库 |
| `jam` / `offline`（扫描） | `failed` + `errorCode` `device.paperJam` / `device.offline`；`mockFaultPage`（默认 1）仅对此二场景，失败前已扫页保留 |
| `offline`（打印） | `failed` + `device.offline` |
| `outOfPaper`（打印） | `paused` + `device.outOfPaper`；`POST .../resume` 同一 `jobId` 继续 |
| `unknown`（打印） | **`status: unknown`** + `print.outcomeUnknown`；禁止用新任务重打补救 |

`mockPages`：1–50；Mock 服务端未传时亦默认 `3`；SDK 在**省略 `deviceId`** 时会在请求里带上 `mockPages: 3`（旧行为）。

**状态与事件**：WebSocket 只推送 `*.jobStatusChanged` 等通知（如 `jobId`、`revision` 等，**不含**完整 `status`）；`status` 与 **`errorCode` 请用 `GET /api/v1/{scan|print}/jobs/{jobId}`**。恢复成功后 `errorCode` 清空。

**重启**：Agent 重启后执行状态不保留；曾 `paused` 的打印任务变为 **`unknown`**，**不可**再 `resume`。其它未完成任务也不会自动续跑。

```ts
const client = createClient({ baseUrl: "http://127.0.0.1:19876" });
await client.scan({}, "k1");

const { jobId } = await client.print(pdf, { mockScenario: "outOfPaper" }, "k2");
// client.watch(onEvent) 收到 print.jobStatusChanged 后再查快照（提交响应未必已是 paused）
```

```ts
let job = await client.job("print", jobId);
const deadline = Date.now() + 30_000;
while (job.status !== "paused" && Date.now() < deadline) {
  await new Promise((r) => setTimeout(r, 200));
  job = await client.job("print", jobId);
}
if (job.status === "paused" && job.errorCode === "device.outOfPaper") {
  await client.resumePrint(jobId);
}
```
