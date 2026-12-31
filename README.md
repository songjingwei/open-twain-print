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

**下载 [v0.1.1 正式版](https://github.com/songjingwei/open-twain-print/releases/tag/v0.1.1)**　[Windows x64 安装包](https://github.com/songjingwei/open-twain-print/releases/download/v0.1.1/OpenTwainPrint-win-x64-setup.exe) · [Mac Apple Silicon 磁盘映像](https://github.com/songjingwei/open-twain-print/releases/download/v0.1.1/OpenTwainPrint-osx-arm64.dmg)

> **源码新增，尚未发布**　Windows 和 macOS 已加入 Bonjour 网络打印机发现、手动添加 IP 和 PDF 直印。v0.1.1 用户请先把打印机添加到系统，再回到「打印」点「刷新」。

## 能用在哪

**日常扫打客户端。** 装上就能选本机 / 网络扫描仪和打印机，预览扫描页，把 PDF 或图片打出去。桌面窗口和浏览器控制台都有，用法接近市面上常见的扫描打印软件，不依赖教育业务站。

**批阅一体机的本机底座。** 教育 Web 不自己对接 TWAIN / 驱动，只调本机 SDK：进纸器扫原卷、收 JPEG，再把只含红勾和分数的痕迹 PDF **原尺寸套印**回同一张纸。纸盒、双面翻边、毫米级偏移都可以指定。OCR、对卷、批阅仍在业务站；本仓库只负责扫打和套印落点。标定步骤见 [套印标定](docs/overprint-calibration.md)，接入见 [业务接入](docs/business-integration.md)。

| 平台 | 扫描 | 打印 |
| --- | --- | --- |
| **Windows x64** | TWAIN / WIA / eSCL | 系统队列静默打 PDF，支持原尺寸与偏移；**Win10 x64** 为交付目标，桌面窗需 **WebView2**（Win10 建议 **1809+**，Win11 通常已带） |
| **macOS Apple Silicon（arm64）** | eSCL | CUPS `lp` |
| 无硬件 / 开发 | 内置 Mock | 内置 Mock |

Linux x64 和 arm64 提供 ZIP，仅供 HTTP 和 Mock 联调，不支持真实设备扫打。

## 客户端预览

以下截图来自当前源码的办公界面，使用模拟复合机演示扫描、打印和任务跟踪。图中的「添加打印机」入口尚未包含在 v0.1.1 中。

<p align="center">
  <img src="docs/img/scan.png" alt="扫描预览，左侧显示三页练习题的缩略图，右侧设置进纸方式和分辨率" width="860">
</p>
<p align="center"><em>扫描：选设备、预览页、导出 JPG / PNG / PDF</em></p>

<p align="center">
  <img src="docs/img/print.png" alt="三页 PDF 的打印预览与纸张、纸盒、双面设置" width="860">
</p>
<p align="center"><em>打印：PDF / 图片预览、份数、双面、纸盒与缩放</em></p>

<p align="center">
  <img src="docs/img/jobs.png" alt="任务记录显示已完成的扫描和模拟打印的出纸跟踪详情" width="860">
</p>
<p align="center"><em>任务记录：本机扫描 / 打印进度</em></p>

## 安装

不需要 Node 或 .NET。进程必须跑在**当前登录用户**的会话里（不是 Windows 服务），扫描仪和打印机才能回调。

Agent 是同一套。教室用桌面窗口请装**完整包**；机房 / 业务站只走浏览器或 SDK 可用更小的 **headless 包**（不含 `desktop/` 桌面壳）。

| | 完整包 | Headless 包 |
| --- | --- | --- |
| Windows x64 | `OpenTwainPrint-win-x64-setup.exe` | `OpenTwainPrint-win-x64-headless-setup.exe` |
| macOS Apple Silicon | `OpenTwainPrint-osx-arm64.dmg` | `OpenTwainPrint-osx-arm64-headless.zip` |
| 使用方式 | 桌面窗口、浏览器、SDK | 浏览器、SDK |

**关窗口 ≠ 停 Agent。** 浏览器也可打开同源办公界面：[http://127.0.0.1:19876/](http://127.0.0.1:19876/)。

正式包见 [GitHub Releases](https://github.com/songjingwei/open-twain-print/releases/latest)，下载后可用同页的 `SHA256SUMS.txt` 校验文件。Windows 便携 ZIP、macOS Headless DMG 和 Linux 其他格式可从 [CI 构建产物](https://github.com/songjingwei/open-twain-print/actions/workflows/ci.yml) 下载。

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

### macOS

仅支持 Apple Silicon（arm64）。从 v0.1.1 起，打开完整版 DMG，把 `OpenTwainPrint.app` 拖入 `Applications`，弹出磁盘映像后从「应用程序」打开。首次启动会把内置服务部署到 `~/Library/Application Support/OpenTwainPrint/agent/`。菜单栏可设置「登录时打开」。关闭窗口或退出桌面后，已启动的 Agent 仍可处理任务。

旧版 ZIP 和 Headless 用户可解压后执行以下命令安装到 `~/Applications/OpenTwainPrint`。如果之前已经安装了 ZIP 版并启用登录自启，换用拖拽版前请先等任务结束，再用原目录的卸载脚本移除旧自启动项，保留数据。

```bash
bash ./install-autostart-mac.sh
# 不拉窗口：加 --headless
```

ZIP 版卸载：`uninstall-autostart-mac.sh`（可选 `--remove-files` / `--remove-data`）。日志在 `~/Library/Logs/OpenTwainPrint/`。

### 网络打印机（未发布）

1. 让电脑与打印机接入同一局域网，在「打印」中点「刷新」。macOS 提示访问本地网络时请选择允许。
2. 如果没有发现设备，点「添加打印机」，输入私网 IP 或 IPP/IPPS 地址，再点「验证并添加」。
3. 在设备列表手动选择目标。支持 PDF 直印且通过能力检查的设备可以绕过系统队列。普通 IPP 不加密。需要驱动、计费、安全打印或偏移校准时，请选择系统队列。

<p align="center">
  <img src="docs/img/network.png" alt="添加网络打印机，在 IP 地址或 IPP 地址框中输入示例地址 192.168.1.20" width="540">
</p>

同一地址只有一台可直印设备和一台 eSCL 扫描仪时，可用「用同一设备扫描 / 打印」切换。[支持条件与排查](docs/faq.md#没有安装系统打印机能直接打印吗)

### 版本更新

办公界面的「检查 Agent 更新」负责扫打引擎、API 和网页。托盘「检查桌面客户端更新…」负责 MyGo 窗口、托盘等原生功能，需要安装包内置更新公钥。Headless 只使用 Agent 更新。[更新方式与限制](docs/faq.md#能自动升级吗)

### 办公界面
- 设备请手选。列表里标「模拟」的只联调，不会走扫描头也不会出纸。
- 纸张就位后再开始。仅查看的队列不能提交。
- 桌面和浏览器的办公界面都支持 PDF、JPG、PNG，可调整文件顺序、页码范围和版式后预览。一次最多 20 个文件、共 50 页，单文件和最终 PDF 各限 10 MB。原卷套印使用单份批阅痕迹 PDF。
- 展开「扫描预设」或「打印预设」，点击一项即可填入常用设置。确认参数后再开始作业。自己的设置可用「保存当前设置」命名保存，红笔套印预设在「原卷套印」中。
- 打印任务的 `completed` 表示系统队列或打印机已接收作业，**不保证已经出纸**。结果未知时请先核对设备，避免重复打印。

界面细节、套印校准、数据目录见 [FAQ](docs/faq.md) 与 [套印标定](docs/overprint-calibration.md)。

## 给业务站：SDK

`@open-twain-print/sdk` 覆盖发现、能力、扫描、打印和事件。不含 Mock 调试接口。接入步骤见 [business-integration.md](docs/business-integration.md)，浏览器示例见 [docs/example/](docs/example/)。

```ts
import { createClient } from "@open-twain-print/sdk";

const client = createClient({ baseUrl: "http://127.0.0.1:19876" });

const devices = await client.discover();
const printers = devices.filter(d => d.canPrint && !d.discoveryOnly && !d.mock);
console.table(printers.map(({ deviceId, name, protocol }) => ({ deviceId, name, protocol })));

// 用户选好打印机和纸盒、确认出纸后，再用同一业务操作的幂等键调用。
async function printA4(deviceId: string, paperTray: string, pdf: Blob, key: string) {
  if (!printers.some(d => d.deviceId === deviceId)) throw new Error("请重新选择打印机");
  const caps = await client.capabilities(deviceId);
  const opts = caps.printOptions;
  const mediaSize = opts?.mediaSizes.find(s => s.widthMm === 210 && s.heightMm === 297);
  if (!opts || !mediaSize || !caps.paperTrays?.includes(paperTray) ||
      !opts.scalingModes.includes("none") || !opts.duplex.includes(false) ||
      !opts.color.includes(false)) throw new Error("请核对纸盒和 A4 黑白单面打印能力");
  return client.print(pdf, {
    deviceId, paperTray, mediaSize, scaling: "none", offsetMm: { x: 0, y: 0 },
    copies: 1, duplex: false, color: false,
  }, key);
}
```

也可把 Agent Skill 装进业务仓库：

```bash
npx skills add songjingwei/open-twain-print --skill open-twain-print
```

HTTP 基路径 `/api/v1`，仅环回。接口用法见 [业务接入](docs/business-integration.md)。常用：健康检查、设备发现与能力、扫描/打印任务、扫描页下载、`WS /api/v1/events`。

## 开发者

需要 Node.js 22、pnpm 10.28.2 和 .NET SDK 10.0.405。构建桌面客户端还需要 Go（`mise.toml` 固定为 1.27.5）。完整构建、打包、e2e、CI Secrets 名称见 [building.md](docs/building.md)。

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
| [CHANGELOG.md](CHANGELOG.md) | 发行记录和未发布变更 |

## 许可

原创代码（Agent、控制台、SDK）为 [Apache License 2.0](LICENSE)，版权见 [NOTICE](NOTICE)。发行包含第三方组件；**NAPS2.Sdk 为 LGPL-2.1-or-later**，用户可替换独立 dll / `NAPS2.Worker.exe`。详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

欢迎修 bug 和补文档。对 `main` 开 PR，用 Mock 跑测试，不要提交 `.p12` 或密钥。贡献按 Apache-2.0 第 5 条授权，**不要求转让版权**。
