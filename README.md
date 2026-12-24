# OpenTwainPrint

本项目通过环回地址提供 HTTP API、WebSocket 事件与三台 Mock 设备，用于本机联调扫描和打印任务。Windows x64 下通过 NAPS2.Sdk 接入扫描仪，并可按队列名称启用 Windows PDF 静默打印。控制台静态资源由 Agent 同源托管（`pnpm build` 输出到 `src/OpenTwainPrint.Agent/wwwroot`，该目录不入库）。

> **数据与隐私**：Agent 将 PDF 与扫描页保存在本机数据目录（见 `OTP_DATA_DIR`）。获得扫描权限的站点可下载其来源的扫描页。请勿使用真实学生个人信息、试卷原件或其它敏感生产数据做联调。

## 本地模拟版已实现

- 默认监听 `http://127.0.0.1:19876`（仅环回，不对外网暴露）
- REST 基路径 `/api/v1`：`health` / `version`、设备与能力、扫描/打印任务、扫描页下载
- 模拟设备与能力；扫描支持 `mockPages`（1–50）、`jpegQuality`、模拟故障场景（`mockScenario` / `mockFaultPage`）；打印支持模拟 `offline` / 缺纸暂停 `outOfPaper` / 结果未知 `unknown`，缺纸可通过 `POST /api/v1/print/jobs/{jobId}/resume` 在同一任务上继续
- 上传限制 **10 MiB**；错误体 `{ error: { code, message } }`
- 同源控制台用 `X-OTP-Console: 1` 访问受保护 API，可管理 HTTPS 业务站点、改权和撤销。跨站通过一次性码换取短期 Bearer，按来源及扫描、打印权限访问
- 校验环回 `Host` 与浏览器 `Origin`，仅精确预授权来源可跨站通过 CORS。WS 必须有同源或预授权的 `Origin`
- `POST /auth/ws-ticket` 一次性短票；`WS /api/v1/events` 首帧 `{ ticket }`，`ready` 后推送任务事件，`ping` / `pong`
- WebSocket 断开不影响已在执行的任务；事件推送不阻塞设备队列
- 数据目录：`OTP_DATA_DIR`（未设置时为系统本机应用数据下的 `OpenTwainPrint`），含 SQLite 与任务文件（含打印 PDF 副本）

## 业务站点接入

1. 启动 Agent，在本机控制台展开「业务站点授权」。填写业务页的 `location.origin`，例如 `https://school.example:8443`，勾选最小所需权限并二次确认。
2. 在同一台机器的 HTTPS 业务页输入一次性码。业务 SDK 用 `createClient({ baseUrl: "http://127.0.0.1:19876", console: false })` 创建实例，先 `await client.pair(code)`，再用该实例查询设备、创建任务和订阅事件。浏览器可能要求授予本地网络访问权限。
3. 在控制台可修改权限、重新生成配对码或撤销。每次确认都会使该来源的旧配对码和会话失效。刷新业务页面也需要重新配对。

见[接入指南](docs/business-integration.md)和[可部署的示例页面](docs/example/index.html)。默认 HTTP/WS 仅供 Mock 联调。生产跨站须使用受信任的 HTTPS/WSS，实测目标浏览器、证书与网络策略。

## Windows 扫描仪

1. 在已登录的 Windows 用户会话中启动 Agent。使用 TWAIN 或 WIA 前先安装适用的驱动。网络扫描仪需要支持 eSCL（AirScan），且本机网络允许设备发现。
2. 打开控制台的「扫描」页，点击「刷新设备」，手动选择扫描仪。协议名称用于区分连接方式。同一台复合机可能通过多个驱动或协议出现，请勿通过不同条目同时操作同一台机器。
3. 使用不含个人信息的 A4 样张，按设备报告的能力选择进纸方式、分辨率和色彩模式。先核对设备名称，再点击「开始真实扫描」。扫描结果以 JPEG 逐页保存。模拟页数和故障参数仅用于 Mock 设备。

使用 eSCL 时，灰度和彩色扫描默认向设备请求 JPEG。纯黑白（`blackWhite`）仍按 1 位黑白模式请求扫描，NAPS2.Sdk 1.6.1 在所选配置支持 PNG 时请求 PNG，否则请求 PDF。打印已引入 Windows PDFium 运行库。eSCL 的 PDF 解码仍需在目标设备验证 NAPS2 的加载配置。所有成功的扫描页最终都保存为 JPEG，`jpegQuality` 控制最终编码质量（1–100，默认 85）。

`GET /api/v1/health` 在 Windows x64 上返回 `mode: "hybrid"`，表示支持真实扫描和模拟设备，其他平台仍返回 `mock`。设备是否可用请以发现结果和能力为准。

只有可信的业务站点才应获得扫描权限。授权后，站点可以发起真实扫描并下载其作业的图像。示例业务页按权限列出设备，选中后读取能力并按任务设置参数。扫描按纸源展示纸型名称和毫米尺寸，打印按设备展示。选择自定义范围后填写宽高，遵守各轴的上下限和已知步长，切换纸源或范围会清空旧尺寸。详见[纸型与自定义范围](docs/business-integration.md#读取纸型与自定义范围)。真机须明确选择并再次确认，联调请选择模拟设备。生产部署前请在目标机型上验证进纸、取消、卡纸、断线和扫描结果。

发布 Windows x64 版本时请保留 `NAPS2.Worker.exe`，供 TWAIN 调用 32 位驱动。发行前需核对 [NAPS2.Sdk 及相关依赖的许可证](docs/technical-design.md#3-适配器与平台策略)。

## Windows PDF 静默打印

默认所有 Windows 队列只读。先在 PowerShell 用 `Get-Printer` 核对名称。示例命令只为本次 Agent 进程指定一个已安装的网络或 USB 队列，按实际名称替换。启动不会提交打印任务。

```powershell
mise exec -- pnpm build
$env:OTP_PRINT_QUEUE = 'iR-ADV C3530 III'
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
```

启用前检查控制台的业务站点授权。所有已获打印权限的站点都可通过 API 向该队列提交作业，控制台确认框只保护控制台操作。停止 Agent 后运行 `Remove-Item Env:OTP_PRINT_QUEUE` 并重新启动即可恢复只读。

1. 在控制台选择「打印」，刷新设备，手动选择目标打印机。先用一页无敏感信息的竖版 A4 PDF 和空白纸测试。确认设备、文件、进纸方向和驱动默认纸盒后点击「提交真实打印」。
2. 控制台按单面、1 份、驱动支持时彩色、原尺寸打印。SDK 还可按能力选择 A3、A5、Letter、黑白或长边双面。仅支持 1–50 页同尺寸竖版 PDF，每页与所选尺寸偏差最多 0.5 mm。PDFium 按 300 DPI 渲染。偏移范围 ±10 mm，正值向右、向下。已补偿驱动报告的左、上硬边距，超出可打印区域的内容会被裁切。
3. `completed` 表示 Windows 接收作业，实体出纸、缺纸恢复和取消状态请在 Windows 队列及设备上核对。进入真机执行阶段后 Agent 拒绝取消。开始提交后遇到错误会报告 `unknown`，禁止自动重打。

## Windows 打印队列发现

打开控制台的「打印」页并点击「刷新设备」。从「发现的队列（仅查看）」选择 Windows 已安装的打印队列，可查看名称、队列状态和可用的驱动信息。Agent 根据端口等信息推断连接类型和协议，无法确定时显示未知或省略。队列状态由 Windows 报告，不能证明实体设备可达。枚举超时时会沿用上次成功的结果，首次枚举尚未完成时可能只显示 Mock 设备。`discoveryOnly: true` 表示仅供查看，控制台会禁用作业提交。Mock 设备仍可独立选择并执行模拟任务。本期未实现网络打印机主动搜索。

查询已安装队列的能力时，Agent 按需读取 Windows 驱动返回的命名纸型和毫米尺寸。对有明确 IPP/IPPS 端口或能通过 WSD 端口 UUID 定位到设备局域网地址的队列，还会发送只读 IPP `Get-Printer-Attributes` 请求。业务示例按来源分别列出 `printPaperSizes` 中的预置和自定义范围。两者的名称、精度和可用范围可能不同。某一来源超时或失败时仍可查看另一来源。仅有驱动的最大和最小纸张信息无法确认支持自定义尺寸。

- 只有控制台和获得打印权限的来源可查看打印队列。队列 ID 基于队列名称生成，重命名后会变化。同一台机器的多个队列会分别列出。只读队列的 `canPrint` 为 `false`，提交打印会返回 `409 device.discoveryOnly`。
- SDK `client.discover()` 调用 `POST /api/v1/devices/discover` 刷新并返回完整设备列表。`client.devices()` 调用 `GET /api/v1/devices` 读取列表。控制台在刷新接口返回 404 或 405 时回退到 GET。
- 原 `Device` 字段继续有效。新增字段均可省略：`connectionType`（`usb`、`network`、`unknown` 或 `virtual`）、`protocol`、`manufacturer`、`model`、`driverName` 和布尔值 `discoveryOnly`。
- 控制台分别保留扫描和打印选择，默认优先使用当前模式下可提交作业的设备。SDK 创建作业时省略 `deviceId`，仍默认使用 `mock-01`。

## 无设备联调

1. 启动 Agent 后打开 `http://127.0.0.1:19876/`，在扫描页顶部选择「模拟 ADF 扫描仪」，按默认 3 页开始扫描。完成后可翻页查看带页码的 A4 算术练习卷。
2. 切到打印页，选择「模拟彩色打印机」，点击「使用模拟批阅痕迹 PDF」。样张采用当前选中的已完成扫描任务的页数，没有已完成的选中任务时生成 1 页。文件只包含预设的红色对错标记、分数和页码，不读取扫描图像，也不执行 OCR 或实际批阅。切换扫描任务后，控制台会清除旧的模拟样张，手动上传的 PDF 会保留。
3. 选择「缺纸」并提交模拟打印。打印任务暂停后切回扫描页，仍可使用独立扫描仪。回到任务记录点击「补纸继续」，原打印任务应完成。

| 设备 ID | 用途 |
| --- | --- |
| `mock-01` | 默认复合机，兼容原有 SDK 调用 |
| `mock-scanner` | 仅扫描，模拟 ADF 自动进纸 |
| `mock-printer` | 仅打印，支持缺纸暂停和恢复 |

设备列表的 `canScan` 与 `canPrint` 标明可用功能。旧 Agent 省略这两个字段时，控制台按复合机处理。同一设备的任务按提交顺序执行，不同设备独立运行。模拟打印会校验请求参数并保存输入 PDF，不模拟打印机光栅化、机械偏移或实际出纸。

### 核对原卷与批阅痕迹

选中已完成的扫描任务，再切到打印页选择相同页数的竖版 A4 批阅 PDF。控制台在本机按页序叠加原卷与 PDF，可翻页、隐藏批阅层、调整透明度或切换到普通 PDF 预览。X、Y 偏移与提交打印的参数共用，正值分别向右、向下移动。透明度和图层显隐只影响预览，提交的仍是原始 PDF。

扫描未完成、页数不符或页序异常时暂停叠加。请人工核对学生、页序和进纸方向，页数相同不能证明原卷与批阅内容对应。屏幕预览无法验证实际走纸精度。

可用 `GET /api/v1/mock/marks.pdf?pages=3` 获取 1–50 页的 A4 测试 PDF，省略页数时默认 1 页。同源控制台调用时需要 `X-OTP-Console: 1`，跨站需打印权限。在同源页面中，可以从设备列表中选取模拟设备，用 SDK 默认参数试跑。业务页面请按[设备能力设置任务参数](docs/business-integration.md#按设备能力设置每个任务)。

```ts
const client = createClient();
const mocks = (await client.devices()).filter(d => d.mock && !d.discoveryOnly);
const scanner = mocks.find(d => d.canScan);
const printer = mocks.find(d => d.canPrint);
if (!scanner || !printer) throw new Error("缺少模拟扫描或打印设备");
const scan = await client.scan({ deviceId: scanner.deviceId });
let snapshot = scan;
const deadline = Date.now() + 30_000;
while (["accepted", "running"].includes(snapshot.status) && Date.now() < deadline) {
  await new Promise((resolve) => setTimeout(resolve, 250));
  snapshot = await client.job("scan", scan.jobId);
}
if (snapshot.status !== "completed") throw new Error(`扫描未完成 ${snapshot.status}`);
const marks = await client.mockMarksPdf(snapshot.pageCount);
await client.print(marks, { deviceId: printer.deviceId });
```

## 尚未实现

- IPP 直接提交、打印机出纸状态跟踪、扫描与打印的真机验收
- 生产级安全、证书部署与安装分发

详见 `docs/technical-design.md`。

## 断线与重试

- 控制台在同一标签页刷新后恢复选中的扫描任务，从第一页重新加载预览。WebSocket 中断期间通过 HTTP 核对任务进度。扫描结束后仍会补取缺失的图像。
- 打印提交响应丢失时，先核对任务记录。在同一标签页使用相同设备、相同参数和字节完全一致的 PDF 重试，控制台会复用原幂等键。刷新后需重新选择文件和参数。浏览器会话存储只记录请求摘要、幂等键和选中的扫描任务 ID，不保存文件内容。
- 收到受理响应后再次提交会创建新任务。关闭标签页、换用其他标签页、更换设备、修改参数或重新生成 PDF 后，不能依赖原键防重。若打印状态为 `unknown`，请先人工核对出纸情况，禁止自动重印。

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

### Windows 打印验证

`dotnet test` 在 Windows x64 上会渲染样张。额外设置 `OTP_TEST_VIRTUAL_PDF=1` 时会通过本机 Microsoft Print to PDF 虚拟队列回读两页测试文件。将 `OTP_TEST_A4_QUEUE` 与 `OTP_PRINT_QUEUE` 设为同一个支持 A4 彩色的队列名可检测驱动边距和偏移，不向该队列发作业。

### 端到端可靠性测试

已安装 Microsoft Edge 的机器可执行 `mise exec -- pnpm test:e2e`。也可将环境变量 `OTP_BROWSER` 设为 `chrome` 以使用已安装的 Chrome。测试会构建 SDK、控制台和 Agent，使用独立的环回端口和临时数据目录运行 Agent，结束后清理测试目录。测试只向模拟设备提交扫描和打印任务。Agent 启动或刷新设备列表时可能会以只读方式枚举本机扫描仪和打印队列。

覆盖原卷与批阅 PDF 的逐页叠加、偏移和页数不符提示、50 页扫描中途断开 WebSocket、末页下载失败后补取、刷新恢复预览、打印响应丢失后同键重试和异参冲突、跨设备并行时取消任务，以及暂停打印时强制终止 Agent 后的恢复。

## 发布（Windows x64 示例）

```bash
mise exec -- pnpm build
mise exec -- dotnet publish src/OpenTwainPrint.Agent -c Release -r win-x64 --self-contained
```

---

**联调提示**：先通过已鉴权 HTTP 调用 `POST /api/v1/auth/ws-ticket`，再连 `WS /api/v1/events`，首帧提交 `{ticket}`。URL 中禁止放令牌或票据。创建任务带 `Idempotency-Key`。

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
// client.watch(onEvent, onState) 收到 print.jobStatusChanged 后再查快照（提交响应未必已是 paused）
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
