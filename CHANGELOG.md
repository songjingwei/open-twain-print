# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and release versions follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- Windows 和 macOS 启动及刷新时通过 Bonjour / mDNS 发现局域网 IPP、IPPS 打印机，保留系统队列。「打印 → 添加打印机」支持验证、保存和移除本机配置的私网地址。
- 支持 PDF 直印的网络设备可按报告的纸型、纸盒、双面和颜色能力提交作业。发送前复核设备身份及 `Validate-Job`，未通过时不发送 PDF。直印暂不支持毫米偏移校准。
- 同一地址的 eSCL 和 IPP 设备能一一对应时，设备列表返回可选字段 `relatedDeviceId`，办公界面可在扫描与打印之间切换。macOS 应用增加本地网络用途说明及 Bonjour 服务声明。

## [0.1.1]

### Fixed

- macOS Apple Silicon 完整版 DMG 改用经过签名和公证的 `OpenTwainPrint.app`。拖入「应用程序」后启动，无需执行 `Install.command`。首次启动自动部署 Agent，菜单栏可选登录自启。
- 打包时挂载 DMG，检查应用签名、Gatekeeper、公证票据及内置服务启动。

## [0.1.0]

### Added

- In-app update checks against GitHub Releases (`/api/v1/update/*`): same platform + full/headless artifact, `SHA256SUMS.txt` verification, Windows silent per-user installer apply, macOS zip + `install-autostart-mac.sh` via Terminal.
- Install `-Headless` / `--headless` (`OTP_HEADLESS`; GUI vs headless as one Agent).
- Windows per-user Inno Setup installer (`OpenTwainPrint-win-x64-setup.exe`): wizard, HKCU autostart via `start-agent.vbs`, optional Authenticode when a cert is configured.
- Smaller **headless** artifacts without `desktop/`：`OpenTwainPrint-win-x64-headless-setup.exe` / `-headless.zip`，以及 macOS / Linux 的 `*-headless.zip`。同一 Agent，浏览器控制台仍可用。
- Production Agent hides mock devices (`OTP_MOCK=1` or Development to list them).
- Docs: README, overview, building, FAQ treat GUI and headless as equal run modes of `OpenTwainPrint.Agent` (browser console always available; closing the window does not stop jobs; headless is not a Windows service).
- Delete finished job history: `POST /api/v1/{scan|print}/jobs/{jobId}/purge`; desktop and console show **删除** on completed / cancelled / failed rows.
- Device-level print tracking: `GET /api/v1/print/jobs/{jobId}/tracking`, TS `printTracking`, .NET `GetPrintTrackingAsync`; Web/Desktop **跟踪出纸** on the selected print job only.

### Changed

- 桌面壳从 Avalonia 换成 **MyGo + 系统 WebView**，仍随包放在 `desktop/OpenTwainPrint.Desktop`，加载 Agent 同源办公界面；关窗口会藏到托盘，不停止 Agent。
- 办公界面（`apps/console` 默认视图）收紧排版：顶栏、设备条与工作区分栏更简洁。
- 办公界面顶栏去掉「调试控制台」入口；`#console` 仍供测试与 Mock 联调直接打开。
- Docs: shipping a user-visible version requires a `v*` GitHub Release; in-app update checks only that, and show “还没有正式发行包” until the first tag exists.
- Windows / macOS / Linux 发行包去掉 pdb、createdump、调试器辅助 dll、控制台 source map 和静态资源的 `.gz`/`.br` 副本，安装体积明显下降。桌面壳改为轻量 Go 二进制，不再带 Avalonia 运行时。

### Fixed

- MyGo 桌面壳在系统 WebView / WebView2 不可用时不再直接退出：留托盘与说明窗，通知用户用浏览器打开环回控制台；Agent 继续跑任务。

[Unreleased]: https://github.com/songjingwei/open-twain-print/compare/v0.1.1...HEAD
[0.1.1]: https://github.com/songjingwei/open-twain-print/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/songjingwei/open-twain-print/releases/tag/v0.1.0
