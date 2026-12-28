# OpenTwainPrint

本机扫描与打印工具及纯 TypeScript SDK。通过环回地址 `http://127.0.0.1:19876` 提供 HTTP API、WebSocket 事件和内置控制台；支持 **Windows x64**（TWAIN / WIA / eSCL 真实扫描与 PDF 静默打印）和 **macOS arm64 / x64**（eSCL / AirScan 真实扫描与 CUPS PDF 静默打印），同时内置模拟设备便于无硬件联调。

扫描与打印任务由 **HTTP** 提交与查询（状态以 HTTP 快照为准）；**WebSocket** 只推送任务变更。同一进程托管 API 与控制台，不对外网口监听。范围、安全模型和仓库地图见 [docs/overview.md](docs/overview.md)。

## 快速开始

环境要求：Node.js 22+（仓库经 mise 管理 `pnpm 10.28.2`）与 `.NET SDK 10.0.405`。

```bash
mise exec -- pnpm install
mise exec -- pnpm build
mise exec -- dotnet run --project src/OpenTwainPrint.Agent   # HTTP/WS；旁路有 desktop/ 时拉起 Avalonia
OTP_HEADLESS=1 mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# 开发时另窗口跑桌面（把 Agent 的 PID 和实际 URL 填进去）：
# mise exec -- dotnet run --project src/OpenTwainPrint.Desktop -- --agent-url http://127.0.0.1:19876 --parent-pid <pid>
```

启动后打开 **http://127.0.0.1:19876/**（`/`）。默认是办公界面；调试控制台在 **http://127.0.0.1:19876/#console**。浏览器始终可用。若发行目录旁有 `desktop/OpenTwainPrint.Desktop[.exe]` 且非无界面会话，Agent 会用**实际绑定**的 loopback `--agent-url` 与 `--parent-pid` 拉起独立 Avalonia 进程；桌面业务**只走 HTTP 与 WebSocket**（`OpenTwainPrint.Client`）。没有桌面文件、`OTP_HEADLESS=1` 或非交互会话时 Agent 仍只当本机服务。关掉桌面窗口不停 Agent。数据目录默认是系统应用数据下的 `OpenTwainPrint`（`OTP_DATA_DIR`）；终态任务默认保留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。

办公界面用法（简短）：

- **两处入口**：发行包有桌面程序时，Agent 会顺带打开独立窗口（关窗口不停后台任务）。浏览器始终可打开 **http://127.0.0.1:19876/** 做同样的扫描/打印/任务；调试控制台在 `/#console`。
- **设备**：请手选，不会自动改用真机。列表里「模拟」只联调、不出纸也不走扫描头；真机才会操作硬件。纸张就位后再开始。仅查看的队列不能提交。
- **浏览器打印**：只选一个 PDF（最大 10 MB），按设备纸张竖版送出；完成只表示系统已接收，请核对实际出纸。
- **桌面打印**：可选 PDF、JPG、PNG（可多文件、按选择顺序，合计最多 50 页 / 单文件 10 MB）。预览可翻页、缩略图、缩放；可设页码（如 `1,3-5` 或当前页）、每张纸 1/2/4/6/9 页、适应纸张或原尺寸。**原尺寸**可能超出纸边被裁掉，内容偏大时请改「适应」。横向只把画面转到竖着的纸上，打印机仍按所选纸型的竖向出纸。
- **桌面扫描**：翻页查看、旋转、保存当前 JPG/PNG；页齐后可按扫描顺序合并为竖版 PDF（图像居中、不裁切）。页未齐时请等完成再导出。

浏览器仍可打开 http://127.0.0.1:19876/ 。关桌面窗口 ≠ 停 Agent 任务。`dotnet run` 的 Agent 输出目录默认**没有** `desktop/`，因此开发直跑通常只有服务；要连调 GUI 请自己 `dotnet run` Desktop，或先打 zip。

- **Linux**：可打 Agent + 桌面 zip，只有 Mock / HTTP API；不带 TWAIN/WIA/CUPS 真机路径。

数据默认保存在系统应用数据目录下的 `OpenTwainPrint`（可通过 `OTP_DATA_DIR` 覆盖）。已完成/已取消/失败的历史任务文件默认保留 7 天并自动清理（可通过 `OTP_RETENTION_DAYS` 调整，`0` 表示禁用）。

## SDK 使用

SDK（`@open-twain-print/sdk`）仅包含核心扫描、打印、设备发现和事件订阅能力，不包含 Mock 业务样张等调试接口。

```ts
import { createClient } from "@open-twain-print/sdk";

const client = createClient({ baseUrl: "http://127.0.0.1:19876" });

// 1. 发现设备与能力
const devices = await client.discover();
const scanner = devices.find((d) => d.canScan && !d.discoveryOnly);
const caps = await client.capabilities(scanner.deviceId);

// 2. 订阅实时事件（直连 WS /api/v1/events，支持心跳和自动重连）
const stop = client.watch(
  (event) => console.log("event:", event),
  (state) => console.log("ws:", state),
);

// 3. 提交扫描任务并拉取扫描页
const scan = await client.scan({
  deviceId: scanner.deviceId,
  dpi: caps.dpi[0] ?? 300,
  colorMode: "grayscale",
  paperSource: caps.paperSources[0] ?? "feeder",
  pageSize: "A4",
});

// 4. 提交 PDF 打印任务
const print = await client.print(pdfBlob, {
  deviceId: printer.deviceId,
  mediaSize: { widthMm: 210, heightMm: 297 },
  scaling: "none",
  offsetMm: { x: 0, y: 0 },
  copies: 1,
  duplex: false,
  color: true,
});

stop();
```

完整浏览器示例见 `docs/example/index.html`。业务接入步骤见 [docs/business-integration.md](docs/business-integration.md)。

## 文档

| 文档 | 读者 |
| --- | --- |
| [docs/overview.md](docs/overview.md) | 当前实现范围、平台、任务语义（先看这篇） |
| [docs/business-integration.md](docs/business-integration.md) | 业务站点如何调 SDK |
| [docs/example/](docs/example/) | 最小浏览器示例 |
| [docs/technical-design.md](docs/technical-design.md) | 早期评审稿（档案；以 overview 与 README 为准） |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | 第三方许可与 LGPL 替换 |

## 业务侧 Agent Skill

源文件：[skills/open-twain-print/SKILL.md](skills/open-twain-print/SKILL.md)。在业务仓库安装后，Claude Code、Cursor、Codex、OpenCode、Pi 等会从 `.agents/skills/` 加载。

```bash
# 当前项目（默认写入 .agents/skills/open-twain-print）
npx skills add songjingwei/open-twain-print --skill open-twain-print

# 用户级（所有项目）
npx skills add songjingwei/open-twain-print --skill open-twain-print -g

# 指定助手，例如只给 Claude Code
npx skills add songjingwei/open-twain-print --skill open-twain-print -a claude-code
```

Pi 也可按 git 包装载仓库里的 `skills/`：

```bash
pi install git:github.com/songjingwei/open-twain-print
```

## API 概览

基路径 `/api/v1`，仅监听本机环回（`127.0.0.1`），默认允许本机跨站 CORS 与直连 WebSocket。

- `GET /api/v1/health` / `GET /api/v1/version`
- `GET /api/v1/devices` / `POST /api/v1/devices/discover`
- `GET /api/v1/devices/{deviceId}/capabilities` / `GET /api/v1/devices/{deviceId}/status`
- `POST /api/v1/scan/jobs`（JSON，`Idempotency-Key` 头）
- `POST /api/v1/print/jobs`（`multipart/form-data`：`metadata` + `pdf`，上限 10 MiB，`Idempotency-Key` 头）
- `GET /api/v1/{scan|print}/jobs` / `GET /api/v1/{scan|print}/jobs/{jobId}` / `DELETE /api/v1/{scan|print}/jobs/{jobId}`
- `GET /api/v1/scan/jobs/{jobId}/pages` / `GET /api/v1/scan/jobs/{jobId}/pages/{pageId}`
- `POST /api/v1/print/jobs/{jobId}/resume`
- `WS /api/v1/events`（连接后立即收到 `{"type":"ready"}`，支持 `ping` / `pong`）

## 真实扫描与打印（Windows & macOS）

- **Windows x64**：通过 NAPS2.Sdk 自动发现 TWAIN、WIA 和 eSCL（AirScan）扫描仪（发布时请保留 `NAPS2.Worker.exe`）；自动发现已安装的 USB / 网络打印队列与驱动纸盒（`paperTray`），默认启用 PDF 静默打印（PDFium 300 DPI 渲染，支持 A4/A3/A5/Letter、双面、色彩与 ±10 mm 硬边距偏移补偿）。虚拟队列（如 `FILE:`、OneNote 等）保持 `discoveryOnly: true`。
- **macOS（Apple Silicon `osx-arm64` & Intel `osx-x64`）**：通过 NAPS2.Sdk 自动发现局域网 eSCL（AirScan）扫描仪；通过系统 CUPS 自动发现已安装的 USB / 网络（IPP / IPPS / AirPrint / SMB）打印队列，解析真实纸盒（`InputSlot`）、纸型、双面与色彩能力，并直接通过 `lp` 静默下发 PDF（支持多份、缩放与 ±10 mm 偏移）。
- **套印校准**：仓库内提供 A4 套印校准样张 `docs/calibration-a4.pdf`（由 `tools/Calibration.cs` 生成）。

## 本地 Mock 联调

Agent 内置三台模拟设备（供控制台与无设备联调使用，不进入 SDK 公共类型）：

| 设备 ID | 用途 |
| --- | --- |
| `mock-01` | 默认复合机 |
| `mock-scanner` | 模拟 ADF 扫描仪（支持 `mockPages`、卡纸/离线/忙等模拟场景） |
| `mock-printer` | 模拟彩色打印机（支持缺纸暂停 `outOfPaper` + `resume` 恢复、离线/结果未知模拟） |

控制台还支持通过 `/api/v1/mock/marks.pdf?pages=N` 生成模拟批阅痕迹 PDF，并与扫描原卷逐页叠加预览。

## 测试与发布

```bash
mise exec -- dotnet test OpenTwainPrint.slnx
mise exec -- pnpm test
mise exec -- pnpm test:e2e   # 需要 Edge 或设置 OTP_BROWSER=chrome
```

Windows x64 一键打包发布（输出 `artifacts/OpenTwainPrint-win-x64.zip`，包含自启安装/卸载脚本与 `THIRD-PARTY-NOTICES.md`）：

```bash
mise exec -- pnpm package:win-x64
```

### Windows x64 安装与用户登录自启

解压 `OpenTwainPrint-win-x64.zip` 后，在解压目录执行（无需管理员权限，默认安装至 `%LOCALAPPDATA%\OpenTwainPrint\app` 并注册当前用户登录自启，运行于用户交互会话以兼容 TWAIN 与打印驱动）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1
```

常用参数：`-InPlace` 原地注册、`-NoStart` 仅注册不立即启动、`-DataDir <路径>`、`-RetentionDays <天数>`。

停止进程并移除自启（可选 `-RemoveFiles` 删除程序文件，`-RemoveData` 删除历史数据）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\uninstall-autostart.ps1
```

第三方开源组件与 LGPL 替换说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

### macOS 打包、代码签名与用户登录自启

在已安装 Apple Developer ID 证书的 Mac 上一键打包并自动签名（同时产出 `osx-arm64` 与 `osx-x64`）：

```bash
mise exec -- pnpm package:mac          # 同时打包 arm64 + x64，自动检测本机 Developer ID Application 证书
mise exec -- pnpm package:mac-arm64    # 仅打包 Apple Silicon
mise exec -- pnpm package:mac-x64      # 仅打包 Intel
```

如需同时提交 Apple 公证，设置 `APPLE_NOTARY_PROFILE`（经 `xcrun notarytool store-credentials` 创建）或 `APPLE_ID` / `APPLE_TEAM_ID` / `APPLE_APP_PASSWORD` 环境变量即可。

**GitHub Actions CI 自动签名与公证**：在仓库 Settings → Secrets and variables → Actions 中配置以下 Secrets 后，`build-test-package-macos` 会自动导入临时钥匙串、完成签名（及可选公证）并在构建结束时清理：

- `APPLE_CERT_P12_BASE64`（必填）：导出的 `Developer ID Application` `.p12` 证书的 Base64 内容（Mac 上执行 `base64 -i cert.p12 | pbcopy`）
- `APPLE_CERT_PASSWORD`（必填）：导出 `.p12` 时设置的密码
- `APPLE_SIGN_IDENTITY`（可选）：指定签名身份名，不填则自动检测证书中的 `Developer ID Application`
- `APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_PASSWORD`（可选）：同时配置三项时自动调用 `xcrun notarytool` 公证

**自动发布 GitHub Release**：推送 `v*` 标签（如 `git tag v0.1.0 && git push origin v0.1.0`）或在 Actions 页面手动触发 `Release` 工作流，会自动构建并发布包含 `OpenTwainPrint-win-x64.zip`、`OpenTwainPrint-osx-arm64.zip`、`OpenTwainPrint-osx-x64.zip` 及 `SHA256SUMS.txt` 的 GitHub Release。

解压 `OpenTwainPrint-osx-arm64.zip`（或 `osx-x64`）后，在目录内注册 `LaunchAgent` 用户登录自启（安装至 `~/Applications/OpenTwainPrint`，日志位于 `~/Library/Logs/OpenTwainPrint/`）：

```bash
bash ./install-autostart-mac.sh
```

停止进程并移除自启（可选 `--remove-files`、`--remove-data`）：

```bash
bash ./uninstall-autostart-mac.sh
```
