<p align="center">
  <img src="./docs/img/logo.svg" width="150" height="150" alt="OpenTwainPrint">
</p>
<h1 align="center">OpenTwainPrint</h1>

<div align="center">

[![License](https://img.shields.io/badge/license-Apache%202.0-blue.svg)](./LICENSE)
[![CI](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml/badge.svg)](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml)

</div>

本机扫描 / 打印 Agent：环回 HTTP API、WebSocket 通知、内置控制台，外加纯 TypeScript SDK。  
**Windows x64**（TWAIN / WIA / eSCL + PDF 静默打印）与 **macOS arm64 / x64**（eSCL + CUPS `lp`）。无硬件时用内置 Mock 联调。

[文档索引](docs/README.md) · [范围说明](docs/overview.md) · [业务接入](docs/business-integration.md) · [安全报告](SECURITY.md) · [Releases](https://github.com/songjingwei/open-twain-print/releases)

> 仓库尚未打 `v*` 标签，GitHub Releases 目前是空的。Windows 用户请用打包脚本打出的 `OpenTwainPrint-win-x64-setup.exe`（无证书时未签名）；其它平台用 zip，或等第一次正式发版。

## 它做什么 / 不做什么

- **做**：发现本机/网络扫描仪与打印队列、提交扫描与 PDF 打印任务、落盘扫描页、把任务状态推给控制台和业务站。只监听 `http://127.0.0.1:19876`，不对外网口。
- **不做**：OCR、批阅、试卷对应、业务编排。人确认纸张就位后再调扫描或上传痕迹 PDF 套印。

任务由 **HTTP** 提交与查询（状态以 HTTP 快照为准）；**WebSocket** 只推送变更。关掉浏览器控制台，已提交任务仍由本机进程继续跑。

## 截图

<!-- console.png TBD：Agent 本机未在跑，禁止合成假截图。启动 http://127.0.0.1:19876/ 后按 docs/img/README.md 补一张真实控制台图。 -->

## 安装（用户）

环境不需要 Node / .NET。**Windows 普通用户：双击 `OpenTwainPrint-win-x64-setup.exe`**（当前用户安装，无需管理员）。macOS 仍是解压 zip 后跑自启脚本。**同一份 payload**，不拆 GUI / headless 两个包。本体永远是 `OpenTwainPrint.Agent`（环回 HTTP/WS + 任务引擎）；Avalonia 只是可选壳，只走 `OpenTwainPrint.Client`。进程必须跑在**交互用户会话**里（不是 Windows 服务 / Session 0），TWAIN 与打印驱动才能回调。

两种运行模式（同一 Agent）：

| | GUI（默认） | Headless |
| --- | --- | --- |
| 桌面窗口 | 有 `desktop/` 时 Agent 拉起 Avalonia | 不拉窗口 |
| 浏览器 | 始终 **http://127.0.0.1:19876/** | 同样；无桌面时的 UI / 调试入口 |
| 怎么选 | 默认安装 | 安装向导勾选「不打开桌面窗口」，或 `-Headless` / `--headless` / `OTP_HEADLESS=1` |
| 任务 | **关窗口 ≠ 停 Agent** | 仍是用户会话里的本机 Agent |

Headless 只表示不拉桌面窗口。没有 `desktop/`、非交互会话、Linux 无 `DISPLAY` 时也不开窗。调试控制台在 **http://127.0.0.1:19876/#console**。

**Windows x64**（给用户：`OpenTwainPrint-win-x64-setup.exe`）：

1. 双击安装程序（英文 / 简体中文向导）。默认装到 `%LOCALAPPDATA%\OpenTwainPrint\app`，勾选登录自启。
2. 需要不拉桌面窗口时，在「附加任务」勾选 headless。
3. 卸载：开始菜单「卸载 OpenTwainPrint」，或「应用和功能」。

没有证书时安装包**未签名**，SmartScreen 可能提示「仍要运行」。IT 静默安装：`OpenTwainPrint-win-x64-setup.exe /VERYSILENT /NORESTART`；headless 加 `/TASKS="autostart,headless"`。

便携 zip（`OpenTwainPrint-win-x64.zip`）仍可用脚本注册自启（无需管理员）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1
# 不拉桌面窗口：
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1 -Headless
```

卸载脚本：`uninstall-autostart.ps1`（可选 `-RemoveFiles` / `-RemoveData`）。常用参数：`-InPlace`、`-NoStart`、`-DataDir`、`-RetentionDays`、`-Headless`。

**macOS**（`OpenTwainPrint-osx-arm64.zip` 或 `osx-x64`），安装到 `~/Applications/OpenTwainPrint`，日志在 `~/Library/Logs/OpenTwainPrint/`：

```bash
bash ./install-autostart-mac.sh
# 不拉桌面窗口：
bash ./install-autostart-mac.sh --headless
```

卸载：`uninstall-autostart-mac.sh`（可选 `--remove-files` / `--remove-data`）。

发行目录旁若有 `desktop/OpenTwainPrint.Desktop[.exe]` 且非 headless，Agent 用**实际绑定**的 loopback `--agent-url` 与 `--parent-pid` 拉起独立 Avalonia。数据目录默认是系统应用数据下的 `OpenTwainPrint`（`OTP_DATA_DIR`）；终态任务默认保留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。

办公界面用法（简短）：

- **两处入口**：GUI 模式下 Agent 可拉起独立窗口（关窗口不停任务）。浏览器 **http://127.0.0.1:19876/** 始终能做扫描/打印/任务，不和 Avalonia 抢「唯一主界面」；调试控制台在 `/#console`。
- **设备**：请手选，不会自动改用真机。列表里「模拟」只联调、不出纸也不走扫描头；真机才会操作硬件。纸张就位后再开始。仅查看的队列不能提交。
- **浏览器打印**：只选一个 PDF（最大 10 MB），按设备纸张竖版送出；完成只表示系统已接收，请核对实际出纸。
- **桌面打印**：可选 PDF、JPG、PNG（可多文件、按选择顺序，合计最多 50 页 / 单文件 10 MB）。预览可翻页、缩略图、缩放；可设页码（如 `1,3-5` 或当前页）、每张纸 1/2/4/6/9 页、适应纸张或原尺寸。**原尺寸**可能超出纸边被裁掉，内容偏大时请改「适应」。横向只把画面转到竖着的纸上，打印机仍按所选纸型的竖向出纸。
- **桌面扫描**：翻页查看、旋转、保存当前 JPG/PNG；页齐后可按扫描顺序合并为竖版 PDF（图像居中、不裁切）。页未齐时请等完成再导出。

本地从源码打包（工具链、自启脚本、CI Secrets 名称见 [docs/building.md](docs/building.md)）：

```bash
mise exec -- pnpm package:win-x64     # zip + OpenTwainPrint-win-x64-setup.exe（本机有 Inno Setup 6）
mise exec -- pnpm package:mac         # arm64 + x64，本机有 Developer ID 则自动签名
mise exec -- pnpm package:linux       # linux-x64 + linux-arm64（无真机驱动，仅 Agent + 桌面）
```

## 开发者快速开始

完整构建 / 打包 / e2e / CI 见 [docs/building.md](docs/building.md)。需要 Node.js 22+（仓库用 mise 钉 `pnpm 10.28.2`）和 `.NET SDK 10.0.405`。

```bash
mise exec -- pnpm install
mise exec -- pnpm build
# GUI：HTTP/WS；发行目录旁有 desktop/ 时拉起 Avalonia
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# Headless：同一 Agent，不拉窗口（浏览器仍可打开 http://127.0.0.1:19876/ ）
OTP_HEADLESS=1 mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# 开发时另窗口跑桌面（把 Agent 的 PID 和实际 URL 填进去）：
# mise exec -- dotnet run --project src/OpenTwainPrint.Desktop -- --agent-url http://127.0.0.1:19876 --parent-pid <pid>
```

关桌面窗口 ≠ 停 Agent 任务。`dotnet run` 的 Agent 输出目录默认**没有** `desktop/`，因此开发直跑通常等于 headless 服务；要连调 GUI 请自己 `dotnet run` Desktop，或先打 zip（仍是一个 zip，含 `desktop/`）。

```bash
mise exec -- dotnet test OpenTwainPrint.slnx
mise exec -- pnpm test
mise exec -- pnpm test:e2e   # 需要 Edge，或 OTP_BROWSER=chrome
```

## SDK

`@open-twain-print/sdk` 只覆盖发现、能力、扫描、打印和事件订阅，不含 Mock 调试接口。

```ts
import { createClient } from "@open-twain-print/sdk";

const client = createClient({ baseUrl: "http://127.0.0.1:19876" });

const devices = await client.discover();
const scanner = devices.find((d) => d.canScan && !d.discoveryOnly);
const caps = await client.capabilities(scanner.deviceId);

const stop = client.watch(
  (event) => console.log("event:", event),
  (state) => console.log("ws:", state),
);

const scan = await client.scan({
  deviceId: scanner.deviceId,
  dpi: caps.dpi[0] ?? 300,
  colorMode: "grayscale",
  paperSource: caps.paperSources[0] ?? "feeder",
  pageSize: "A4",
});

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

浏览器示例：[docs/example/](docs/example/)。接入步骤：[docs/business-integration.md](docs/business-integration.md)。

业务仓库也可装 Agent Skill（[skills/open-twain-print/SKILL.md](skills/open-twain-print/SKILL.md)）：

```bash
npx skills add songjingwei/open-twain-print --skill open-twain-print
```

## 文档

先看 [docs/README.md](docs/README.md)（按用户 / 接入 / 开发 / 法务分流）。

| 文档 | 读者 |
| --- | --- |
| [docs/README.md](docs/README.md) | 文档索引（用户 / 接入 / 开发 / 法务） |
| [docs/overview.md](docs/overview.md) | 当前实现范围、平台、任务语义 |
| [docs/business-integration.md](docs/business-integration.md) | 业务站如何调 SDK |
| [docs/example/](docs/example/) | 最小浏览器示例 |
| [docs/building.md](docs/building.md) | 构建、打包、自启、CI Secrets **名**、e2e |
| [docs/faq.md](docs/faq.md) | 环回、出纸、unknown 禁止重印、Linux、Mock、HTTPS、幂等、数据目录 |
| [试卷二次套印精度与偏移标定](docs/overprint-calibration.md) | 偏差诊断、补偿计算、原卷回印验收 |
| [docs/calibration-a4.pdf](docs/calibration-a4.pdf) | A4 套印校准页 |
| [docs/technical-design.md](docs/technical-design.md) | 早期评审稿（档案；以 overview 与 README 为准） |
| [SECURITY.md](SECURITY.md) | 漏洞私下报告 |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 如何提 PR |
| [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) | 行为准则 |
| [CHANGELOG.md](CHANGELOG.md) | 未发版变更 |
| [LICENSE](LICENSE) / [NOTICE](NOTICE) | Apache-2.0 与版权声明 |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | 第三方许可与 LGPL 替换 |

## API 概览

基路径 `/api/v1`，仅环回。默认本机跨站 CORS 与直连 WebSocket。

- `GET /api/v1/health` / `GET /api/v1/version`
- `GET /api/v1/devices` / `POST /api/v1/devices/discover`
- `GET /api/v1/devices/{deviceId}/capabilities` / `GET /api/v1/devices/{deviceId}/status`
- `POST /api/v1/scan/jobs`（JSON，`Idempotency-Key` 头）
- `POST /api/v1/print/jobs`（`multipart/form-data`：`metadata` + `pdf`，上限 10 MiB，`Idempotency-Key` 头）
- `GET /api/v1/{scan|print}/jobs` / `GET /api/v1/{scan|print}/jobs/{jobId}` / `DELETE /api/v1/{scan|print}/jobs/{jobId}`（取消） / `POST /api/v1/{scan|print}/jobs/{jobId}/purge`（删除终态记录）
- `GET /api/v1/scan/jobs/{jobId}/pages` / `GET /api/v1/scan/jobs/{jobId}/pages/{pageId}`
- `POST /api/v1/print/jobs/{jobId}/resume`
- `WS /api/v1/events`（连接后立即 `{"type":"ready"}`，支持 `ping` / `pong`）

## 真实扫描与打印

- **Windows x64**：NAPS2.Sdk 发现 TWAIN、WIA、eSCL；发布包请保留 `NAPS2.Worker.exe`。发现 USB / 网络打印队列与驱动纸盒（`paperTray`），PDFium 300 DPI 静默打印，支持 A4/A3/A5/Letter、双面、色彩与 ±10 mm 硬边距偏移。虚拟队列（`FILE:`、OneNote 等）为 `discoveryOnly: true`。
- **macOS**：NAPS2.Sdk 发现局域网 eSCL；CUPS 发现 USB / 网络队列，解析 `InputSlot`、纸型、双面与色彩，用 `lp` 静默下发 PDF。
- **Linux**：可打 Agent + 桌面 zip，只有 Mock / HTTP API；不带 TWAIN/WIA/CUPS 真机路径。
- **套印校准**可按[标定指南](docs/overprint-calibration.md)打印 [A4 校准页](docs/calibration-a4.pdf)，测量四角和中心的偏差。

打印 `completed` 表示已进入系统队列或 `lp` 成功，**不保证已经出纸**。真实扫描/打印驱动仍是 Windows 与 macOS。

## 本地 Mock

发行安装包 / zip（Production）**默认不列出**模拟设备，避免现场选错机。本地 `dotnet run`（Development）会列出；也可设 `OTP_MOCK=1` 强制打开、`OTP_MOCK=0` 强制关闭。

| 设备 ID | 用途 |
| --- | --- |
| `mock-01` | 默认复合机 |
| `mock-scanner` | 模拟 ADF（`mockPages`、卡纸/离线/忙） |
| `mock-printer` | 模拟彩色机（缺纸 `paused` + `resume`、离线/结果未知） |

控制台可用 `/api/v1/mock/marks.pdf?pages=N` 生成批阅痕迹 PDF（仅 Mock 开启时）。Mock 不进入 SDK 公共类型，不能当签收。

## 从源码打包与 CI 签名

工具链、zip 脚本、登录自启参数、e2e 与 **GitHub Actions secret 名称**（不写密钥值）见 [docs/building.md](docs/building.md)。不要把 `.p12` 或密码提交进仓库。

## 贡献

欢迎修 bug 和补文档。请先读 [CONTRIBUTING.md](CONTRIBUTING.md)：对 `main` 开 PR，用 Mock 跑 `dotnet test` / `pnpm test`，不要提交 `.p12` 或密钥。贡献按 [Apache-2.0](LICENSE) 第 5 条授权，**不要求转让版权**。参与时请遵守 [行为准则](CODE_OF_CONDUCT.md)。

## 许可

本仓库原创代码（Agent、控制台、`@open-twain-print/sdk`）以 [Apache License 2.0](LICENSE) 授权。版权声明见 [NOTICE](NOTICE)。

发行包还包含第三方组件。**NAPS2.Sdk 为 LGPL-2.1-or-later**：采用常规目录发布、独立 dll / `NAPS2.Worker.exe`，用户可替换。完整列表与替换说明见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
