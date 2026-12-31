# 常见问题

条目来自当前 [overview.md](overview.md) 与接入约定，不是新的产品承诺。更细的对接步骤见 [business-integration.md](business-integration.md)。

## 为什么只能访问 127.0.0.1？能给教室里的别的电脑扫吗？

不能当网络扫描网关。Agent **只监听环回**（默认 `http://127.0.0.1:19876`），`Host` 必须匹配监听端口。业务页和 Agent 必须在**同一台用户机器**的浏览器里对话；服务器去请求 `127.0.0.1` 打到的是服务器自己。

跨站请求默认回显 `Origin` CORS，并响应 Private Network Access 预检。本机其它进程也能打环回——环回不是多用户安全边界。

## 没有安装系统打印机，能直接打印吗？

**v0.1.1 用户**请先在系统中添加打印机。Mac 上进入「系统设置 → 打印机与扫描仪」，添加后回到「打印」点「刷新」。「连接正常」只表示界面能连接本机 Agent。

**以下功能尚未发布。** Windows x64 和 macOS Apple Silicon 会在启动及刷新时通过 Bonjour / mDNS 查找 `_ipp._tcp` 和 `_ipps._tcp` 服务，同时保留系统打印队列。设备需要在同一局域网内并允许 IPP。macOS 如有提示，请允许访问本地网络。访客 Wi-Fi 隔离、跨网段或禁用组播时，自动发现可能找不到打印机。

在「打印」中点「添加打印机」，输入 `192.168.1.20`（默认 `ipp://192.168.1.20:631/ipp/print`）或实际的 IPP / IPPS 地址。仅允许其他设备的私网 IPv4、IPv6 ULA 地址和端口 631，IPPS 还支持 443。IPPS 需要受信任且匹配 IP 地址的证书。普通 IPP 不加密，请核对设备并只在可信网络上使用。通过验证的地址保存在本机数据目录的 `network-printers.txt`，最多 16 个。移除已保存的地址不影响 Bonjour 自动发现。

直印需要设备声明支持 PDF、Print-Job、Validate-Job、可用纸型和设备标识。仅支持 AirPrint 光栅格式、需要登录或无法确认能力时，请使用系统打印队列。直印目前不支持毫米偏移校准；有套印精度要求时优先使用经实测的系统队列。若同一地址只有一台 eSCL 扫描仪和一台可直印的打印机，可在设备提示处切换扫描和打印。已安装的系统队列和网络直印是两条可选路径。

## 打印任务已经 `completed`，为什么打印机还没出纸？

`completed` 表示 Windows 队列、macOS CUPS 或直连 IPP 打印机已接受作业。不保证走纸、碳粉、纸盒对、或已经落到托盘。套印仍要人核对纸面。Windows 进队列之后，取消/暂停走系统打印队列，不走 Agent 的 `DELETE`。

## 任务变成 `unknown` 了，业务站可以自动再打一份吗？

**不可以。** `unknown` 表示进程崩溃或结果不明，纸可能已经出去一部分。自动重印会双份。要人看机器和队列后再决定。

状态机：`accepted` → `running` → `completed` | `cancelled` | `failed`；打印可因缺纸等进入 `paused`，再 `resume`。漏掉的 WebSocket 事件不能当真相，以 HTTP 快照 + `revision` / `pageId` 为准。

## Windows 10 低版本 / 没有 WebView2 能用吗？

**Agent 与扫打引擎**仍面向 **Windows 10 x64**（与 [overview](overview.md) 一致）。能否装得上还取决于 **.NET 10 运行时** 在你校镜像上能否安装——这要在目标 Win10 构建号上实测，文档不替你做签收。

**MyGo 桌面壳**（`desktop/OpenTwainPrint.Desktop`）在 Windows 上使用 **Edge WebView2 Runtime**（MyGo 官方要求 Win10 单独安装；Win11 通常已带）。WebView2 与 Edge 一样，实务上多按 **Windows 10 版本 1809（内部版本 17763）及以上 x64** 规划；比这更早的 Win10（如部分 1607 镜像）**不要指望桌面窗**，即使能装上 Evergreen Runtime，也仍须真机验收。

| 用法 | Win10 低版本时 |
| --- | --- |
| **Headless 包** / `OTP_HEADLESS=1` / 只开浏览器 | 不依赖桌面壳；打开 <http://127.0.0.1:19876/> 即可（需本机有可用浏览器） |
| **完整包桌面窗** | 需 x64 + WebView2；IT 可预装 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)（Evergreen Bootstrapper，当前用户即可） |
| **验收基线** | 设计稿建议 **Win10 22H2 x64（19045）** 作对标；更低版本（如 1809 LTSC）建议在入校前单独记构建号与浏览器/WebView2 版本 |

桌面壳创建 WebView 失败时**不会**停 Agent。壳会留在托盘，弹出说明并提示用浏览器打开环回控制台（托盘也可选「在浏览器中打开」）。已提交任务不受影响。

## 支持 Linux 吗？

**不在产品范围。** 扫描后端会抛 `PlatformNotSupportedException`，也没有产品打印适配。交付平台是 **Windows x64**（TWAIN / WIA / eSCL + 系统队列 PDF）和 **macOS Apple Silicon（arm64）**（eSCL + CUPS `lp`）。学校签收仍以 Win10 x64 真机为准，macOS 不能替代。

## 控制台里 Mock 设备能当验收吗？

不能。`mock-01` / `mock-scanner` / `mock-printer` 只给没硬件时联调，**安装包默认不出现在设备列表里**。本地 `dotnet run` 或 `OTP_MOCK=1` 才列出。Mock 和 CI **不能签收**。P0（清洁安装、ADF、套印公差、休眠唤醒、卡纸）必须现场记在真机上。SDK 公共类型也不包含 Mock 调试接口。

虚拟打印队列（`FILE:`、OneNote 等）是 `discoveryOnly: true`：能看纸型，不能提交打印。

## HTTPS 教育站连不上 Agent，浏览器报混合内容？

HTTPS 页面默认不能打 `http://127.0.0.1`。通常要让本机 Agent 也提供 HTTPS，证书与 CSP 见 [business-integration.md](business-integration.md)。SDK 只接受环回 `http(s)://127.0.0.1` / `localhost` / `[::1]`。不要从 URL、查询参数或 `postMessage` 动态读 Agent 地址。

## GUI 和 headless 有什么区别？没有窗口还能扫打吗？

是**同一个** `OpenTwainPrint.Agent`，不是两套扫打引擎。Headless 可以是：完整包里勾选「不打开桌面窗口」/ `-Headless` / `OTP_HEADLESS=1`；或安装更小的 **headless 包**（Windows `*-headless-setup.exe` / `*-headless.zip`，不含 `desktop/`）。浏览器 <http://127.0.0.1:19876/> 仍是 UI / 调试入口；HTTP/WS 与任务引擎一样可用。

**能扫打**，但仍是用户交互会话里的本机 Agent。Headless ≠ Windows 服务 / Session 0。TWAIN 与打印驱动仍要登录后的交互桌面会话。

## 关掉控制台标签页，扫描会停吗？

不会。控制台只是同源静态页。已提交任务由本机 Agent 继续跑，直到完成、失败或取消。卸载/结束 Agent 进程才会停。

## 关掉 Windows 窗口，任务会停吗？

**不会。** 有托盘时关窗会隐藏界面，托盘「退出」只关闭桌面进程。Agent 继续处理已提交的任务，可在浏览器打开 <http://127.0.0.1:19876/> 查看或请求取消。已经交给系统或设备的作业还需检查相应队列。

## 这套系统做 OCR、批阅、对卷吗？

不做。没有试卷对应、没有业务编排。教育站在人确认纸张就位后再调扫描，或上传痕迹 PDF 做套印。ADF 出口和打印纸盒是两套东西，卡纸后也要人按约定重放。

## 套印对不齐怎么办？

先按原尺寸打印 [A4 校准页](calibration-a4.pdf)，量两条 100 mm 标尺，再比较四角和中心。若各点在多张纸上都向同一方向偏移相近距离，可用 `offsetMm` 反向补偿。若每张偏差不同，先检查走纸稳定性。详见[试卷二次套印精度与偏移标定](overprint-calibration.md)。

## 同一请求提交两次会打两份吗？

扫描/打印创建带 `Idempotency-Key`。同键同体复用同一 `jobId`；同键异体返回 `409 idempotency.conflict`。不要把完整幂等键写进日志、URL 或埋点。

## 数据放哪？会不会一直占盘？

默认数据目录由 .NET `SpecialFolder.LocalApplicationData` 决定，可用 `OTP_DATA_DIR` 覆盖：

- Windows：`%LOCALAPPDATA%\OpenTwainPrint`
- macOS 任务数据默认在 `$HOME/.local/share/OpenTwainPrint`，设置了 `XDG_DATA_HOME` 时使用其下的 `OpenTwainPrint`。拖拽版的 Agent 程序文件在 `~/Library/Application Support/OpenTwainPrint/agent/`。使用 ZIP 登录脚本时，进程日志位于 `~/Library/Logs/OpenTwainPrint/`。

终态任务默认留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。扫描页和上传的 PDF 当敏感材料，不要写进日志或埋点。

## Mac 提示无法验证 Install.command，怎么办？

v0.1.0 完整版使用独立安装脚本。请从 [GitHub Releases](https://github.com/songjingwei/open-twain-print/releases/latest) 下载 v0.1.1 或更新的完整版 DMG，将 `OpenTwainPrint.app` 拖入「应用程序」，弹出映像后再启动。无需放宽系统安全设置。

## 能自动升级吗？

办公界面的「检查 Agent 更新」读取 GitHub Releases 的 `v*` 版本，按平台和安装方式下载对应文件，用 `SHA256SUMS.txt` 校验。托盘的「检查桌面客户端更新…」单独使用 MyGo 的 `desktop-v*` 签名更新。网络打印和办公页面随 Agent 升级。

- **Windows** 使用对应的完整或 Headless 安装程序静默升级。
- **macOS** 拖拽版从 DMG 校验应用签名和版本后部署新 Agent。旧目录版和 Headless 使用 ZIP 及包内登录脚本。
- **限制**：进行中的扫描/打印任务会阻止检查与安装；Release 资产缺哈希或校验失败时不会安装；Linux 发行包仅可检查/手动下载，不支持一键覆盖。

本地构建和 CI 测试包不会出现在应用内更新列表中。开发者可查阅[发版流程](building.md#打-v-release应用内升级的前提)。
