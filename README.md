<p align="center">
  <img src="docs/img/logo.svg" width="120" height="120" alt="OpenTwainPrint">
</p>

<h1 align="center">OpenTwainPrint</h1>

<p align="center">本机扫描 / 打印 Agent：教室里当普通扫打客户端用；教育 Web 接上 SDK，就能把现有复合机做成批阅一体机。</p>

<div align="center">

[![License](https://img.shields.io/badge/license-Apache%202.0-blue.svg)](./LICENSE)
[![CI](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml/badge.svg)](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml)

[文档](docs/README.md) · [范围](docs/overview.md) · [业务接入](docs/business-integration.md) · [FAQ](docs/faq.md) · [Releases](https://github.com/songjingwei/open-twain-print/releases)

</div>

只监听 `http://127.0.0.1:19876`，不对外网口。任务由 HTTP 提交与查询，WebSocket 只推变更。关掉窗口或浏览器后，已提交任务仍由本机进程继续跑。

## 能用在哪

**日常扫打客户端。** 装上就能选本机 / 网络扫描仪和打印机，预览扫描页，把 PDF 或图片打出去。桌面窗口和浏览器控制台都有，用法接近市面上常见的扫描打印软件，不依赖教育业务站。

**批阅一体机的本机底座。** 教育 Web 不自己对接 TWAIN / 驱动，只调本机 SDK：进纸器扫原卷、收 JPEG，再把只含红勾和分数的痕迹 PDF **原尺寸套印**回同一张纸。纸盒、双面翻边、毫米级偏移都可以指定。OCR、对卷、批阅仍在业务站；本仓库只负责扫打和套印落点。标定步骤见 [套印标定](docs/overprint-calibration.md)，接入见 [业务接入](docs/business-integration.md)。

| 平台 | 扫描 | 打印 |
| --- | --- | --- |
| **Windows x64** | TWAIN / WIA / eSCL | 系统队列静默打 PDF，支持原尺寸与偏移；**Win10 x64** 为交付目标，桌面窗需 **WebView2**（Win10 建议 **1809+**，Win11 通常已带） |
| **macOS Apple Silicon（arm64）** | eSCL | CUPS `lp` |
| 无硬件 / 开发 | 内置 Mock | 内置 Mock |

Linux 可打包 Agent + 桌面，只有 Mock 与 HTTP，没有真机驱动。

<p align="center">
  <img src="docs/img/scan.png" alt="扫描预览" width="720">
</p>
<p align="center"><em>扫描：选设备、预览页、导出 JPG / PNG / PDF</em></p>

<p align="center">
  <img src="docs/img/print.png" alt="打印预览" width="720">
</p>
<p align="center"><em>打印：PDF / 图片预览、份数、双面、纸盒与缩放</em></p>

<p align="center">
  <img src="docs/img/jobs.png" alt="任务记录" width="720">
</p>
<p align="center"><em>任务记录：本机扫描 / 打印进度</em></p>

## 安装

不需要 Node 或 .NET。进程必须跑在**当前登录用户**的会话里（不是 Windows 服务），扫描仪和打印机才能回调。

Agent 是同一套。教室用桌面窗口请装**完整包**；机房 / 业务站只走浏览器或 SDK 可用更小的 **headless 包**（不含 `desktop/` 桌面壳）。

| | 完整包 | Headless 包 |
| --- | --- | --- |
| Windows | `OpenTwainPrint-win-x64-setup.exe` | `OpenTwainPrint-win-x64-headless-setup.exe` |
| 窗口 | 有 `desktop/` 时拉起 MyGo 桌面壳（系统 WebView） | 没有桌面文件，不拉窗口 |
| 浏览器 | 始终 [http://127.0.0.1:19876/](http://127.0.0.1:19876/) | 同样 |
| 完整包上不开窗 | 向导勾选「不打开桌面窗口」，或 `-Headless` / `OTP_HEADLESS=1` | 不需要 |

**关窗口 ≠ 停 Agent。** 浏览器也可打开同源办公界面：[http://127.0.0.1:19876/](http://127.0.0.1:19876/)。

### Windows

双击 `OpenTwainPrint-win-x64-setup.exe`（当前用户安装，无需管理员）。默认装到 `%LOCALAPPDATA%\OpenTwainPrint\app`，可勾选登录自启。只要浏览器控制台、不要桌面窗口时，改用 `OpenTwainPrint-win-x64-headless-setup.exe`（同一安装目录与卸载项，从完整包改 headless 会删掉残留的 `desktop/`）。卸载用开始菜单或「应用和功能」。

没有代码签名时 SmartScreen 可能提示「仍要运行」。IT 静默安装：

```text
OpenTwainPrint-win-x64-setup.exe /VERYSILENT /NORESTART
OpenTwainPrint-win-x64-setup.exe /VERYSILENT /NORESTART /TASKS="autostart,headless"
OpenTwainPrint-win-x64-headless-setup.exe /VERYSILENT /NORESTART /TASKS="autostart"
```

便携 zip 也可用登录自启脚本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1
# 不拉窗口：加 -Headless
```

卸载：`uninstall-autostart.ps1`（可选 `-RemoveFiles` / `-RemoveData`）。

正式安装包从 [Releases](https://github.com/songjingwei/open-twain-print/releases) 的 `v*` 版本下载。测试包可从 [CI](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml) 成功运行页面的 Artifacts 下载。Linux x64 和 arm64 正式版各提供一个完整 ZIP，仅用于 HTTP 和 Mock 联调。Windows 便携 ZIP、macOS Headless DMG 和 Linux 其他格式可从 CI 下载。

**桌面客户端和 Agent 分开更新。** 托盘「检查桌面客户端更新…」通过 MyGo 更新窗口、托盘和原生功能，需要安装时已嵌入更新公钥。办公界面的「检查 Agent 更新」升级扫打引擎、API 和网页资源。Headless 只使用 Agent 更新。两个入口都从 GitHub Releases 获取正式版本，详见[构建和更新](docs/building.md#桌面客户端独立更新)。

### macOS

仅支持 Apple Silicon（arm64）。从 v0.1.1 起，打开完整版 DMG，把 `OpenTwainPrint.app` 拖入 `Applications`，弹出磁盘映像后从「应用程序」打开。首次启动会把内置服务部署到 `~/Library/Application Support/OpenTwainPrint/agent/`。菜单栏可设置「登录时打开」。关闭窗口或退出桌面后，已启动的 Agent 仍可处理任务。

旧版 ZIP 和 Headless 用户可解压后执行以下命令安装到 `~/Applications/OpenTwainPrint`。如果之前已经安装了 ZIP 版并启用登录自启，换用拖拽版前请先等任务结束，再用原目录的卸载脚本移除旧自启动项，保留数据。

```bash
bash ./install-autostart-mac.sh
# 不拉窗口：加 --headless
```

ZIP 版卸载：`uninstall-autostart-mac.sh`（可选 `--remove-files` / `--remove-data`）。日志在 `~/Library/Logs/OpenTwainPrint/`。

### 办公界面（简短）

- Windows / macOS 可自动发现局域网 IPP 打印机，也可以在「打印 → 添加打印机」输入私网 IP。支持 PDF 直印的设备无需先加到系统，详见[网络打印说明](docs/faq.md#没有安装系统打印机能直接打印吗)。
- 设备请手选。列表里标「模拟」的只联调，不会走扫描头也不会出纸。
- 纸张就位后再开始。仅查看的队列不能提交。
- 桌面和浏览器的办公界面都支持 PDF、JPG、PNG，可调整文件顺序、页码范围和版式后预览。一次最多 20 个文件、共 50 页，单文件和最终 PDF 各限 10 MB。原卷套印使用单份批阅痕迹 PDF。
- 展开「扫描预设」或「打印预设」，点击一项即可填入常用设置。确认参数后再开始作业。自己的设置可用「保存当前设置」命名保存，红笔套印预设在「原卷套印」中。
- `completed` 表示系统已接收作业，**不保证已经出纸**。

界面细节、套印校准、数据目录见 [FAQ](docs/faq.md) 与 [套印标定](docs/overprint-calibration.md)。

## 给业务站：SDK

`@open-twain-print/sdk` 覆盖发现、能力、扫描、打印和事件。不含 Mock 调试接口。接入步骤见 [business-integration.md](docs/business-integration.md)，浏览器示例见 [docs/example/](docs/example/)。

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

也可把 Agent Skill 装进业务仓库：

```bash
npx skills add songjingwei/open-twain-print --skill open-twain-print
```

HTTP 基路径 `/api/v1`，仅环回。完整路由见 [overview.md](docs/overview.md)。常用：健康检查、设备发现与能力、扫描/打印任务、扫描页下载、`WS /api/v1/events`。

## 开发者

需要 Node.js 22+（仓库用 mise 钉 `pnpm 10.28.2`）和 `.NET SDK 10.0.405`。完整构建、打包、e2e、CI Secrets 名称见 [building.md](docs/building.md)。

```bash
mise exec -- pnpm install
mise exec -- pnpm build
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# 不拉窗口：OTP_HEADLESS=1 mise exec -- dotnet run --project src/OpenTwainPrint.Agent

mise exec -- dotnet test OpenTwainPrint.slnx
mise exec -- pnpm test
mise exec -- pnpm test:e2e   # 需要 Edge，或 OTP_BROWSER=chrome
```

`dotnet run` 的输出目录默认没有 `desktop/`，所以开发直跑通常没有桌面窗口。要连调 GUI，先 `bash tools/build-desktop.sh windows amd64 <agent输出目录>/desktop`，再运行 `OpenTwainPrint.Desktop.exe --agent-url http://127.0.0.1:19876 --parent-pid <pid>`，或先打 zip。

本地打包：

```bash
mise exec -- pnpm package:win-x64     # 完整 + headless 的 zip / setup.exe（本机有 Inno Setup 6）
mise exec -- pnpm package:mac         # Apple Silicon (arm64)
mise exec -- pnpm package:linux       # 仅 Agent + 桌面，无真机驱动
```

**Mock**：发行包默认不列出模拟设备。本地 `dotnet run`（Development）会列出；`OTP_MOCK=1` 强制打开，`OTP_MOCK=0` 强制关闭。Mock 不能当签收。

## 文档

先看 [docs/README.md](docs/README.md)。

| 文档 | 用途 |
| --- | --- |
| [overview.md](docs/overview.md) | 范围、平台、任务语义 |
| [business-integration.md](docs/business-integration.md) | 业务站调 SDK |
| [building.md](docs/building.md) | 构建、打包、自启、CI |
| [faq.md](docs/faq.md) | 环回、出纸、unknown、Mock、HTTPS |
| [overprint-calibration.md](docs/overprint-calibration.md) | 套印偏差与 [A4 校准页](docs/calibration-a4.pdf) |
| [SECURITY.md](SECURITY.md) | 漏洞私下报告 |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 如何提 PR |
| [CHANGELOG.md](CHANGELOG.md) | 未发版变更 |

## 许可

原创代码（Agent、控制台、SDK）为 [Apache License 2.0](LICENSE)，版权见 [NOTICE](NOTICE)。发行包含第三方组件；**NAPS2.Sdk 为 LGPL-2.1-or-later**，用户可替换独立 dll / `NAPS2.Worker.exe`。详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

欢迎修 bug 和补文档。对 `main` 开 PR，用 Mock 跑测试，不要提交 `.p12` 或密钥。贡献按 Apache-2.0 第 5 条授权，**不要求转让版权**。
