# Contributing / 贡献指南

Thanks for looking at OpenTwainPrint. This is a localhost scan/print agent for Windows x64 and macOS. Linux is out of scope.

欢迎贡献。本项目是本机扫描 / 打印 Agent，产品范围是 **Windows x64** 与 **macOS**（仅 Apple Silicon arm64）。**Linux 不在范围。**

## Before you open anything / 动手前

1. Search [existing issues](https://github.com/songjingwei/open-twain-print/issues) and pull requests first.
2. Security problems: **do not** file a public issue. Follow [SECURITY.md](SECURITY.md).
3. Pick the right type:
   - **Bug** — something already documented does not work.
   - **Feature** — new capability, new device class, or API change.
   - **Question** — how to use the agent / SDK; GitHub Discussions if enabled, otherwise a question issue.

请先搜 [Issues](https://github.com/songjingwei/open-twain-print/issues)。漏洞走 [SECURITY.md](SECURITY.md)，不要公开贴利用细节。

## Dev environment / 开发环境

Pinned in `mise.toml` and `global.json`:

- **Node.js** 22+
- **pnpm** 10.28.2
- **.NET SDK** 10.0.405
- **Go** 1.27.5（`src/desktop`，编办公桌面壳）

```bash
mise exec -- pnpm install
mise exec -- pnpm build
mise exec -- dotnet run --project src/OpenTwainPrint.Agent
```

Console: http://127.0.0.1:19876/

Windows packaging uses PowerShell (`tools/package-win-x64.ps1`). macOS packaging uses `tools/package-mac.sh`. You do not need both machines to send a docs or SDK-only PR, but platform-specific device code should be tested on that OS.

## Tests / 测试

```bash
mise exec -- dotnet test OpenTwainPrint.slnx
mise exec -- pnpm test
# optional, needs Edge (or OTP_BROWSER=chrome):
mise exec -- pnpm test:e2e
```

### Mock vs real hardware

- Default CI and most unit/e2e paths use **Mock** (`mock-01`, `mock-scanner`, `mock-printer`). Mock is for wiring, jobs, and the HTTP/WS contract. **It is not hardware sign-off.**
- Real TWAIN / WIA / eSCL / CUPS bugs need the scanner or printer **model**, protocol, OS, and whether Mock can reproduce it. Say so in the PR.
- Print `completed` means the job reached the OS queue or `lp`, not that paper left the device.

默认 CI 走 Mock。真机问题请写清机型、协议、系统；Mock 能复现也请标明。Mock **不能**当签收。

## Pull requests / 提 PR

- Branch from and target **`main`**.
- Keep PRs focused. Agent, SDK, console, and docs can land together if they are one change.
- Do **not** commit secrets, `.p12` files, Apple/notarization passwords, `APPLE_APP_PASSWORD`, or raw API keys. CI uses GitHub Secrets.
- Do **not** rewrite `LICENSE` unless the change is the point of the PR.
- Fill `.github/PULL_REQUEST_TEMPLATE.md`.
- **Shipping a user-visible version** is not a PR: push a `v*` tag (e.g. `v0.1.0`) so [Release](.github/workflows/release.yml) publishes GitHub Release assets. In-app “检查更新” only sees those Releases; without the tag the UI says there is no published package. Steps: [docs/building.md](docs/building.md#打-v-release应用内升级的前提).

对 **`main`** 开 PR。不要提交证书、密码、密钥。

## License of contributions / 贡献许可

By submitting a pull request or other intentional contribution, you license that contribution under the [Apache License 2.0](LICENSE) (see **§5 Submission of Contributions**), without extra terms, unless you state otherwise in writing.

**We do not require copyright assignment.** You keep your copyright. Apache-2.0 §5 is a license grant, not a transfer.

提交即按 Apache-2.0（LICENSE 第 5 条）授权，**不要求转让版权**。

## Code of Conduct

Please follow the [Contributor Covenant](CODE_OF_CONDUCT.md).
