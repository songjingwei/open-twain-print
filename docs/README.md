# 文档

OpenTwainPrint 是本机扫描 / 打印 Agent（环回 HTTP + WebSocket）和给教育业务站用的 TypeScript SDK。可以当普通扫打客户端，也可以让教育 Web 把现有复合机做成批阅一体机（扫原卷、痕迹 PDF 套印）。  
先按角色选一篇；**当前实现以 overview 与仓库根 README 为准**，不要把早期评审稿当产品承诺。

仓库尚未打 `v*` 标签。Windows 用户用 `OpenTwainPrint-win-x64-setup.exe`（或更小的 `*-headless-setup.exe`）；其它平台用 zip / `*-headless.zip`。应用内「检查更新」要求已发 GitHub Release：推 `v*` 标签，步骤见 [building.md · 打 `v*` Release](building.md#打-v-release应用内升级的前提)。开发者从源码跑见 [building.md](building.md)。

## 先读哪篇

### 用户（装 Agent、开控制台）

1. [仓库 README · 安装](../README.md#安装) — Windows 双击 setup.exe；macOS 解压 zip 后自启（默认 GUI，headless 不拉窗口）、打开控制台
2. [overview.md](overview.md) — 做什么 / 不做什么、平台、运行形态（GUI / headless）、任务语义
3. [faq.md](faq.md) — 环回、出纸、`unknown`、GUI vs headless、Linux、Mock、HTTPS
4. [试卷二次套印精度与偏移标定](overprint-calibration.md) — 配合 [A4 校准页](calibration-a4.pdf) 测量偏差、计算补偿、验证原卷回印

控制台：<http://127.0.0.1:19876/>（浏览器始终可用；无桌面时的 UI / 调试入口）。完整包可拉 MyGo 桌面壳；headless 包不含 `desktop/`。两种都不是 Windows 服务 / Session 0。关 GUI 窗口 ≠ 停 Agent；托盘「退出」只关桌面壳，不停 Agent。进程必须跑在**交互用户会话**里，TWAIN / 打印驱动才能回调。

### 业务接入（教育站调 SDK）

1. [overview.md](overview.md) — 范围与状态机
2. [business-integration.md](business-integration.md) — 发现、能力、扫描、打印、幂等、证书与 CSP
3. [example/](example/) — 最小浏览器页（`index.html` + `business.js`）
4. [faq.md](faq.md) — 混合内容、`completed` ≠ 出纸、禁止按 `unknown` 重印

SDK 包：`@open-twain-print/sdk`。Agent Skill：[skills/open-twain-print/SKILL.md](../skills/open-twain-print/SKILL.md)。

### 开发者（改代码、打包、CI）

1. [building.md](building.md) — Node 22、mise、.NET 10.0.405、脚本、zip、自启、CI Secrets 名、e2e
2. [overview.md](overview.md) — 仓库结构与验收缺口
3. [faq.md](faq.md) — 范围边界，避免把 Mock / Linux 写进验收

提 PR 前按 [building.md](building.md) 能本地构建，并读 [CONTRIBUTING.md](../CONTRIBUTING.md) 与 [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md)。安全问题不要开公开 Issue，走 [SECURITY.md](../SECURITY.md)。

### 法务 / 发行

| 文件 | 内容 |
| --- | --- |
| [LICENSE](../LICENSE) | 本仓库原创代码：Apache-2.0 |
| [NOTICE](../NOTICE) | 版权声明 |
| [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) | 第三方许可；**NAPS2.Sdk 为 LGPL-2.1-or-later**，发行包须可替换 |
| [SECURITY.md](../SECURITY.md) | 漏洞私下报告；环回不是多用户边界 |
| [CONTRIBUTING.md](../CONTRIBUTING.md) | 如何提 PR |
| [CODE_OF_CONDUCT.md](../CODE_OF_CONDUCT.md) | 行为准则 |
| [CHANGELOG.md](../CHANGELOG.md) | 未发版变更（尚无 `v*`） |

## 全目录

| 文档 | 读者 | 说明 |
| --- | --- | --- |
| [README.md](README.md) | 所有人 | 本页：按用户 / 接入 / 开发 / 法务分流 |
| [overview.md](overview.md) | 所有人 | 当前实现范围、平台、任务语义 |
| [business-integration.md](business-integration.md) | 接入方 | 业务站如何调 SDK |
| [device-status.md](device-status.md) | 接入方、现场运维 | 查询卡纸、进纸器、纸盒、耗材与任务进度 |
| [example/](example/) | 接入方 | 最小浏览器示例 |
| [building.md](building.md) | 开发者 | Node 22、mise、.NET 10.0.405、打包脚本、自启、CI Secrets **名**、e2e |
| [faq.md](faq.md) | 所有人 | 环回、出纸、`unknown`、GUI vs headless、Linux、Mock、HTTPS、幂等、数据目录 |
| [overprint-calibration.md](overprint-calibration.md) | 现场、接入方 | 试卷二次套印、坐标换算与验收记录 |
| [overprint-design.md](overprint-design.md) | 产品、开发、接入方 | 试卷二次套印服务与客户端技术方案（设计草案） |
| [calibration-a4.pdf](calibration-a4.pdf) | 现场 | A4 套印校准 |
| [img/README.md](img/README.md) | 维护者 | logo / 控制台截图约定（禁止合成假图） |
| [LICENSE](../LICENSE) | 法务 | Apache-2.0 |
| [NOTICE](../NOTICE) | 法务 | 版权声明 |
| [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) | 法务 | 第三方与 LGPL 替换 |
| [SECURITY.md](../SECURITY.md) | 安全 | 私下报告漏洞 |
| [CONTRIBUTING.md](../CONTRIBUTING.md) | 贡献者 | 如何提 PR |
| [technical-design.md](technical-design.md) | 档案 | **v0.1 评审稿，未随实现改写** |

[technical-design.md](technical-design.md) 是档案。正文里仍有配对码、macOS 非交付等旧结论——那是评审时的设想，不是现在的代码。当前实现以 [overview.md](overview.md) 与仓库根 [README](../README.md) 为准。
