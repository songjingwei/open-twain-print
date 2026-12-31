# 从源码构建与打包

本文面向 Agent、SDK、控制台和桌面客户端开发者。安装方式见[仓库 README](../README.md#安装)，平台范围与任务语义见[项目概览](overview.md)。

## 工具链

| 工具 | 版本 | 钉在 |
| --- | --- | --- |
| Node.js | **22**（CI `setup-node` 的 `node-version: 22`） | 未写入 `mise.toml`；本机请自行装 22+ |
| pnpm | **10.28.2** | `mise.toml`、`package.json` 的 `packageManager` |
| .NET SDK | **10.0.405**（`rollForward: disable`） | `mise.toml`、`global.json` |
| Go | **1.27.5** | `mise.toml` 固定开发版本。`src/desktop/go.mod` 要求 1.27.3 或更高，并固定 MyGo CLI 版本。 |

推荐用 [mise](https://mise.jdx.dev/)：

```bash
mise trust   # 首次在本仓库
mise install
mise exec -- pnpm install
```

没有 mise 时，手动对齐上表后再 `pnpm install`。`pnpm` 工作区根脚本在仓库根 `package.json`。

## 日常命令

```bash
mise exec -- pnpm install
mise exec -- pnpm build          # SDK + 控制台（控制台进 Agent wwwroot）
mise exec -- pnpm typecheck
mise exec -- pnpm test           # 前端包测试
mise exec -- dotnet test OpenTwainPrint.slnx
# GUI：HTTP/WS；旁路有 desktop/ 时拉起 MyGo 桌面壳
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# Headless：同一 Agent，不拉窗口；浏览器仍可打开 http://127.0.0.1:19876/
OTP_HEADLESS=1 mise exec -- dotnet run --project src/OpenTwainPrint.Agent
# 先编桌面壳，再手动连调：
# bash tools/build-desktop.sh windows amd64 artifacts/win-x64/OpenTwainPrint/desktop
# artifacts/win-x64/OpenTwainPrint/desktop/OpenTwainPrint.Desktop.exe --agent-url http://127.0.0.1:19876 --parent-pid <pid>
```

Agent 仍是 `net10.0`。`tools/build-desktop.mjs` 用 `src/desktop/go.mod` 固定的 `go tool mygo build` 构建桌面客户端。Windows 使用 `desktop/OpenTwainPrint.Desktop.exe`，macOS 使用 `desktop/OpenTwainPrint.Desktop.app`，Linux 使用 `desktop/opentwainprint-desktop`。完整 zip 带 `desktop/`；另打 **headless zip**（无 `desktop/`）。无桌面文件、`OTP_HEADLESS=1`、非交互、或 Linux 无 `DISPLAY` 时只跑 HTTP/WS。关掉桌面窗口不会停已提交任务。`dotnet run` 默认没有 `desktop/`，开发直跑通常等于 headless。

`pnpm build` 只编 `@open-twain-print/sdk` 和 `@open-twain-print/console`。Agent 本体用 `dotnet run` / `dotnet publish`。

仓库根 `package.json` 脚本：

| 脚本 | 作用 |
| --- | --- |
| `pnpm build` | 编 SDK + 控制台（控制台进 Agent `wwwroot`） |
| `pnpm typecheck` | 前端类型检查 |
| `pnpm test` | SDK / 控制台单测 |
| `pnpm test:e2e` | Playwright 可靠性用例（见下；**不在 CI**） |
| `pnpm package:win-x64` | `tools/package-win-x64.ps1` → 完整 + headless 的 zip；（有 Inno Setup 6 时）两份 setup.exe |
| `pnpm package:mac` / `pnpm package:mac-arm64` | `tools/package-mac.sh --rid osx-arm64 --auto-sign`（仅 Apple Silicon） |
| `pnpm package:linux` | `tools/package-linux.sh --rid all`（无真机驱动） |

## 端到端测试

```bash
mise exec -- pnpm test:e2e
```

脚本会先编 SDK，再跑 `tests/e2e/reliability.test.mjs`（node:test + Playwright）。它会 `dotnet build -f net10.0` Agent（无 WebView2），Vite 编控制台到临时目录，再以 `OTP_HEADLESS=1` 拉起进程，避免弹出窗口。默认浏览器通道是 **Edge**（`chromium.launch({ channel: 'msedge' })`）。没有 Edge 时：

```bash
OTP_BROWSER=chrome mise exec -- pnpm test:e2e
```

真机扫描 / 打印不在这条测试里。Mock 过线不能当学校签收。

`ci.yml` / `release.yml` **不跑** `pnpm test:e2e`，只跑 `pnpm test` 与 `dotnet test OpenTwainPrint.slnx`。e2e 要本机有 Edge（或 `OTP_BROWSER=chrome`）和能拉起 Agent 的环境，请在改控制台 / SDK 合同后本地跑。

## 打发行包

产物进 `artifacts/`。前端会先 `pnpm build`，除非脚本加了 skip。

**Windows x64**（在 Windows 上跑；self-contained `win-x64` Agent + Go 桌面壳）。发布后会去掉 pdb / dump helper / 控制台 source map，不把调试符号打进 zip 和 setup.exe。桌面壳是系统 WebView + 轻量 Go 二进制，不再带 Avalonia 运行时。

```bash
mise exec -- pnpm package:win-x64
# 等价：powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-win-x64.ps1
```

得到：

- `artifacts/OpenTwainPrint-win-x64.zip` 与 `-setup.exe`（完整，含 `desktop/`）
- `artifacts/OpenTwainPrint-win-x64-headless.zip` 与 `-headless-setup.exe`（无 `desktop/`；本机或 CI 需 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 的 `ISCC.exe`。没有 ISCC 时只打 zip 并警告）

完整 zip 内必须有 `OpenTwainPrint.Agent.exe`、`desktop/OpenTwainPrint.Desktop.exe`、`wwwroot/index.html`、**`NAPS2.Worker.exe`**、**`pdfium.dll`**（静默打印）、`LICENSE`、`NOTICE`、`THIRD-PARTY-NOTICES.md`、`start-agent.vbs`、`install-autostart.ps1`、`uninstall-autostart.ps1`。headless zip 同样，但**没有** `desktop/`。两套安装程序共用 AppId，装到 `%LOCALAPPDATA%\OpenTwainPrint\app`；headless 安装会删除旧完整包留下的 `desktop/`。写当前用户 `Run` 键（`wscript.exe` 调 `start-agent.vbs`，不经过 PowerShell 执行策略）。CI 在已 `pnpm build` 后会传 `-SkipFrontendBuild`，并用 Chocolatey 装 Inno Setup。

**Windows Authenticode（可选，现在可以没有证书）**：`tools/sign-win.ps1` 在打 zip 前签 Agent / Desktop / `NAPS2.Worker.exe`，编译安装包后再签 `setup.exe`。未配置证书时只警告、产物未签名。不要提交 `.pfx` / `.p12`。本机或 CI 环境变量（只列名字）：

| 变量 | 用途 |
| --- | --- |
| `WINDOWS_CERT_PFX_PATH` | 本机 PFX 路径 |
| `WINDOWS_CERT_PFX_BASE64` | CI 用：PFX 的 Base64 |
| `WINDOWS_CERT_PASSWORD` | 该 PFX 的密码 |
| `WINDOWS_SIGN_THUMBPRINT` | 可选。证书已在机器/用户存储时用 SHA1 指纹（`signtool /sha1`） |
| `WINDOWS_TIMESTAMP_URL` | 可选。默认 `http://timestamp.digicert.com` |

还需要 PATH 或 Windows SDK 里的 `signtool.exe`。没有 SDK 且没有证书时脚本直接跳过，不失败。

**macOS**（在 macOS 上跑；`--auto-sign`：钥匙串里有 `Developer ID Application` 才签名）：

```bash
mise exec -- pnpm package:mac          # Apple Silicon (arm64)
# bash tools/package-mac.sh --rid osx-arm64 --auto-sign
```

得到 `OpenTwainPrint-osx-arm64.zip`（含 `desktop/`），以及对应的 `*-headless.zip`（无桌面）。包内含 Agent、控制台、许可文件、`install-autostart-mac.sh`、`uninstall-autostart-mac.sh`。

本机公证（可选，不要把密码写进仓库）：

- 钥匙串 profile：`APPLE_NOTARY_PROFILE`（或 `--notary-profile`）
- 或同时设置环境变量 `APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_PASSWORD`

签名身份：`APPLE_SIGN_IDENTITY` 或 `--sign-identity`；`--auto-sign` 会从钥匙串猜 `Developer ID Application: …`。没有证书时脚本会警告并打出未签名包。

## 打 `v*` Release（应用内升级的前提）

「检查 Agent 更新」读取 [GitHub Releases](https://github.com/songjingwei/open-twain-print/releases) 中已发布的 `v*` 版本。提交到 `main`、上传 Actions 测试包或在本机打包都不会触发用户升级。

1. CHANGELOG 里写清这一版要公布的变更。
2. 从 `main` 上已验证的提交创建新的 `v主版本.次版本.修订号` 标签并推送。先用 `git tag --list 'v*'` 检查已有版本，避免复用。手动运行 **Release** 时填写已存在且尚未发布的标签。工作流检出对应提交，带 `-rc.1` 等后缀的标签会标为预发布。
3. 等工作流将以下产物上传到 **GitHub Release**。
   - Windows x64 提供完整和 Headless 两个 EXE 安装程序。
   - macOS arm64 提供完整 DMG 和两个版本的 ZIP。完整 DMG 由 MyGo 生成，用户将 `OpenTwainPrint.app` 拖入 Applications 即可。CI 会挂载映像、验证应用入口并在独立端口测试内置服务。拖拽版升级 Agent 时验证新版 DMG 中的应用签名、团队和版本，再把服务解压到用户目录。旧版安装和 Headless 继续使用 ZIP。
   - Linux x64 和 arm64 各提供一个完整版 ZIP，仅用于 HTTP 和 Mock 联调。其他格式可从 CI 的 Artifacts 下载。
   - **`SHA256SUMS.txt`**（必需；应用下载后按此校验，没有哈希不装）
4. 发布时工作流把 `OTP_APP_VERSION` 写进 Agent 程序集。桌面版本来自 `src/desktop/mygo.json`。客户端只对应 **同一平台 + 同一 full/headless** 的资产。预发行默认不计入检查；本机 `OTP_UPDATE_PRERELEASE=1` 才包含预发行。

## 登录自启脚本

打进发行目录的脚本在 `tools/`。进程必须在用户登录后的交互会话里跑（不是 Session 0 / 系统服务），否则 TWAIN 与打印驱动无法回调。不需要管理员。完整包与 headless 包是同一 Agent；headless 包只是不带 `desktop/`。`OTP_HEADLESS` 仍可在完整包上不开窗。都不是 Windows 服务。

**Windows 用户**用 `OpenTwainPrint-win-x64-setup.exe`（向导勾选自启 / headless）。便携 zip 或脚本安装（解压后在包目录）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\install-autostart.ps1 -Headless
```

常用参数：`-InPlace`、`-NoStart`、`-DataDir`、`-RetentionDays`、`-Headless`。默认装到 `%LOCALAPPDATA%\OpenTwainPrint\app`，写当前用户 `Run` 键 `OpenTwainPrintAgent`（`wscript` + `start-agent.vbs`）。`-DataDir` / `-RetentionDays` 写入安装目录的 `otp-user.env`。

卸载：`uninstall-autostart.ps1`（可选 `-RemoveFiles` / `-RemoveData`）。

**macOS 拖拽版**在菜单栏选择「登录时打开」。以下脚本用于 **ZIP 版**，默认安装到 `~/Applications/OpenTwainPrint`，日志位于 `~/Library/Logs/OpenTwainPrint/`。

```bash
bash ./install-autostart-mac.sh
bash ./install-autostart-mac.sh --headless
```

参数：`--source-dir`、`--install-dir`、`--in-place`、`--no-start`、`--data-dir`、`--retention-days`、`--headless`。卸载：`uninstall-autostart-mac.sh`（`--remove-files` / `--remove-data`）。

数据目录由 .NET `SpecialFolder.LocalApplicationData` 决定，可用 `OTP_DATA_DIR` 覆盖：

- Windows：`%LOCALAPPDATA%\OpenTwainPrint`（安装目录默认是其下的 `app`）
- macOS：`$HOME/.local/share/OpenTwainPrint`（若设了 `XDG_DATA_HOME` 则用该目录；`uninstall-autostart-mac.sh --remove-data` 回退同一路径）

macOS **日志**在 `~/Library/Logs/OpenTwainPrint/`，不是数据目录。终态任务默认留 7 天（`OTP_RETENTION_DAYS`，`0` 关闭）。

## GitHub Actions 与 Secrets 名称

在仓库 Settings → Actions → General 启用 Actions，允许使用 `actions/*` 和 `pnpm/action-setup`。日常构建只读仓库，无需证书、PAT 或更新密钥。发布任务单独申请 `contents: write`，需仓库或组织策略允许。建议保护 `v*` 和 `desktop-v*` 标签，仅允许可信维护者发布。

- [CI](../.github/workflows/ci.yml) 在推送到 `main`、向 `main` 提交 PR 或手动运行时执行。四个目标分别测试并打包，校验 ZIP 内容，在 Actions 运行页面保留 14 天。常规 CI 不读取签名私钥。
- [Release](../.github/workflows/release.yml) 在 Agent 标签或手动触发时复用 CI，按 [发布文件清单](../tools/release-assets.txt) 上传 7 个包和 `SHA256SUMS.txt`。签名证书可选。首次发行前应配置桌面更新公钥。
- [Desktop updates](../.github/workflows/desktop-release.yml) 单独发布桌面签名更新，必须配置下文的 MyGo 公私钥。
- [macOS Signing Verification](../.github/workflows/mac-signing.yml) 可从 `main` 手动触发签名、公证和 Gatekeeper 验证，仅上传测试包。

CI 用 Node **22** + `global.json` 里的 SDK。前端 `pnpm install --frozen-lockfile`。

Windows job 额外认这些 **secret 名**（空着就打未签名 setup.exe，不失败）：

| Secret | 用途 |
| --- | --- |
| `WINDOWS_CERT_PFX_BASE64` | Authenticode 证书 PFX 的 Base64；与下一行同时非空才签名 |
| `WINDOWS_CERT_PASSWORD` | 该 PFX 的密码 |
| `WINDOWS_TIMESTAMP_URL` | 可选。覆盖默认时间戳服务器 |

macOS job 只认这些 **GitHub Actions secret 名**（仓库 Settings → Secrets；这里只列名字，不要把真实值写进 git）：

| Secret | 用途 |
| --- | --- |
| `APPLE_CERT_P12_BASE64` | Developer ID 证书的 p12，Base64；与下一行同时非空才导入临时钥匙串 |
| `APPLE_CERT_PASSWORD` | 该 p12 的密码 |
| `APPLE_SIGN_IDENTITY` | 可选。传给打包脚本的签名身份 |
| `APPLE_ID` | 公证用 Apple ID（三项都有才跑 notarytool） |
| `APPLE_TEAM_ID` | 公证用 Team ID |
| `APPLE_APP_PASSWORD` | 公证用 app-specific password |

没有 p12 时 macOS 仍会生成 ZIP 和 DMG，未通过 Developer ID 签名和公证的应用可能被 Gatekeeper 阻止。job 结束会删临时钥匙串。不要提交 `.p12`、密码或钥匙串 profile。

本机脚本额外认 `APPLE_NOTARY_PROFILE`（CI 工作流正文里没有同名 secret）。

## 用私有仓库的 M4 构建 Agent 的 macOS 包

日常 Push、PR 和 `desktop-v*` 更新继续使用 GitHub 托管运行器。只有 `v*` 的 Agent Release 和手动的 **M4 package bridge** 使用跨仓库调度。不要把个人电脑的 Runner 注册到公开仓库。

1. 在私有仓库 `songjingwei/open-twain-print-build` 配置 `MYGO_UPDATER_PUBLIC_KEY` 变量和 `APPLE_CERT_P12_BASE64`、`APPLE_CERT_PASSWORD`、`APPLE_ID`、`APPLE_TEAM_ID`、`APPLE_APP_PASSWORD` 五个 Actions Secrets。这里只需要桌面更新公钥。
2. 由仓库所有者创建有期限的 fine-grained PAT，仅选私有构建仓库，授予 Actions 读写和默认 Metadata 读取权限。保存到主仓库 Actions Secret `MAC_BUILD_TOKEN`。不要把该值写到 Variables、工作流输入或日志中。
3. 在主仓库 `main` 上手动运行 **M4 package bridge**，验证未签名测试包的调度和回传。测试会把完整和 Headless 的 ZIP、DMG 作为公开仓库的 Actions 产物保留 7 天。私有仓库的 **M4 macOS packages** 勾选 `sign` 可单独验证签名和公证。
4. 在主仓库设置 Actions 变量 `USE_M4_RUNNER=true` 启用正式发布。主仓库与私有仓库都检查标签解析出的提交属于公开仓库的 `main` 历史。私有仓库在托管 Linux 上完成校验，仅所有者可调度。macOS 任务固定检出该 SHA，主仓库只下载对应运行编号、提交和签名类型的产物。
5. M4 构建失败会阻止发布。临时改用云端时，在 **Release** 中填写同一个尚未发布的标签并勾选 `hosted_mac`。长期停用可将 `USE_M4_RUNNER` 改为 `false`，并撤销令牌。保护两边的 `main`、工作流文件和发布标签，限制写入者。当前用户运行的 Runner 能访问该用户的本地文件。

## 桌面客户端独立更新

目录版由 Agent 启动 MyGo，传入环回 URL 和父进程 PID。macOS 拖拽版由 MyGo 启动或复用 Agent，服务程序独立存放在 `~/Library/Application Support/OpenTwainPrint/agent/<版本>/`。桌面升级不停止 Agent，重启桌面前请保存尚未提交的操作。扫描、打印、PDF 预览等 SolidJS 页面由 Agent 的 `wwwroot` 提供，随 Agent 发版。独立发布应保持 `--agent-url`、`--parent-pid` 和 `/api/v1` 向后兼容。

1. 在 `src/desktop` 运行 `go tool mygo keygen`，将私钥备份在仓库外。把 `mygo-update.pub` 内容设置为 GitHub Actions 仓库变量 `MYGO_UPDATER_PUBLIC_KEY`，把 `mygo-update.key` 内容设置为同名体系的 Secret `MYGO_UPDATER_PRIVATE_KEY`。签名密钥与平台代码签名证书独立。
2. **首次完整包发布前配置公钥**。本地打包可通过同名环境变量传入公钥。没有公钥仍可开发和打包，MyGo 不会自更新，需手动安装含公钥的完整包。已有 `.mygo-files` 的客户端在应用内 Agent 升级时会保留，完整包手动重装可替换它。
3. 更新 `src/desktop/mygo.json` 的 `version`，提交后推送完全匹配的 `desktop-v<version>` 标签。`desktop-release.yml` 生成各平台的 `update-*.json`、已签名的 `.tar.gz` 和可用的 `.delta`，发布时保持 Agent 的 latest 标记。预发布版本使用带连字符的版本号。首版没有增量基线，离线测试可设 `OTP_SKIP_DELTAS=1`。
4. 在旧的已配置客户端点托盘「检查桌面客户端更新…」，验证版本、下载、重启、托盘和浏览器入口。MyGo 默认自动检查，用户可在更新窗口选择稍后安装。测试 Agent 的 `v*` 升级后再检查桌面版本是否保留。Headless 包应始终没有 `desktop/`。

本地可用 `node tools/build-desktop.mjs windows amd64 artifacts/desktop` 检查安装目录。测试发布时同时设置两个密钥变量与 `GITHUB_REF_NAME=desktop-v<version>`，追加 `--release` 并使用独立输出目录。此命令只生成更新资产。不要在工作区保存私钥或把测试公钥用于正式版。

官方参考 [MyGo 分发](https://mygo.run/zh/docs/distribution)、[签名与增量更新](https://mygo.run/zh/docs/updates)、[原生更新插件](https://mygo.run/zh/docs/plugins/updater)。

## 相关路径

| 路径 | 职责 |
| --- | --- |
| `src/OpenTwainPrint.Agent` | HTTP/WS、控制台静态资源；启动后可选拉起 `desktop/` |
| `src/OpenTwainPrint.Client` | 独立 net10.0 HTTP/WS 客户端（无 Core/Agent 引用） |
| `src/desktop` | MyGo 桌面壳；WebView 加载 Agent 办公界面，托盘/关窗行为。无系统 WebView 时托盘 + 说明窗，提示浏览器打开环回地址 |
| `src/OpenTwainPrint.Core` | 任务引擎与适配器 |
| `packages/sdk` | 对外 TS SDK |
| `apps/console` | SolidJS 控制台 |
| `tests/` | Core / Client 单测与 Playwright e2e |
| `tools/package-win-x64.ps1` / `tools/package-mac.sh` / `tools/package-linux.sh` | 打 zip；Win 另编 Inno 安装包 |
| `tools/build-desktop.sh` / `tools/build-desktop.ps1` | 交叉编译桌面壳到 `desktop/` |
| `tools/win-installer.iss` / `tools/ChineseSimplified.isl` / `tools/sign-win.ps1` / `tools/start-agent.vbs` | Windows 向导（含简体中文）、可选签名、无窗口启动 |
| `tools/install-autostart*.ps1` / `*.sh` | 登录自启（zip / 脚本路径） |
