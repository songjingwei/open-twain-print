---
name: open-twain-print
description: 业务站点接入本机 OpenTwainPrint：检测/说明本机 Agent、用 @open-twain-print/sdk 或 HTTP/WebSocket 发现设备、提交扫描与 PDF 打印、订阅任务事件、处理幂等与未知态。用户要对接 127.0.0.1:19876、本机扫描、静默打印、capabilities 或扫描页下载时使用。不要修改 OpenTwainPrint 仓库源码，除非用户明确要求改 Agent 本身。
---

# 接入 OpenTwainPrint

本 skill 给 **业务项目** 的 coding agent：在老师电脑上的浏览器里调用本机 Agent。不要实现 OCR、批阅、试卷对应；那些属于业务系统。

文档（安装后仍从 GitHub 阅读，不要假设当前仓库是 OpenTwainPrint）：

- 范围：https://github.com/songjingwei/open-twain-print/blob/main/docs/overview.md
- 业务接入：https://github.com/songjingwei/open-twain-print/blob/main/docs/business-integration.md
- 浏览器示例：https://github.com/songjingwei/open-twain-print/tree/main/docs/example
- 安装与打包：https://github.com/songjingwei/open-twain-print/blob/main/README.md

## 两端分别是什么

| 端 | 是什么 | 业务侧怎么用 |
| --- | --- | --- |
| **Server（Agent）** | 老师机器上的用户进程，只监听环回 | 安装并保持运行；浏览器访问 `http://127.0.0.1:19876/` 可打开控制台做试扫试打 |
| **Client（SDK）** | `@open-twain-print/sdk`，浏览器或同源前端 | `createClient({ baseUrl })` 调 HTTP；`watch()` 订 WS。也可用 fetch 直连同一 API |

默认地址：`http://127.0.0.1:19876`。HTTP `/api/v1` 是权威状态；`WS /api/v1/events` 只通知。关控制台页不会停已提交任务。业务 **服务器** 去请求 `127.0.0.1` 会打到服务器自己，必须从 **用户浏览器** 发。

Windows x64：TWAIN / WIA / eSCL 扫描 + 系统队列 PDF 打印。macOS：eSCL 扫描 + CUPS `lp`。无硬件时 Agent 仍有 Mock 设备，联调用，不要当生产签收。Linux 不是产品范围。

## 接入前检查

1. 本机 Agent 已启动（GitHub Release 解压后的登录自启脚本，或开发者本机运行 Agent）。
2. `GET http://127.0.0.1:19876/api/v1/health` 为 JSON。浏览器可能弹出「本地网络」权限，须允许。
3. 业务页 CSP：`connect-src` 含 Agent 的 http(s) 与 ws(s)；预览图需要 `img-src blob:`。
4. 业务站若是 **HTTPS**，混合内容通常要求 Agent 也 HTTPS/WSS，证书 SAN 覆盖所用环回名。HTTP 业务站可用默认 `http://`。
5. `baseUrl` 写死为部署约定（一般为 `http://127.0.0.1:19876`）。**禁止**从查询参数、hash、跳转、`postMessage` 读取地址。SDK 只接受 `127.0.0.1` / `localhost` / `[::1]` 的 http(s) origin。

工作区可 `import { createClient, OtpError } from "@open-twain-print/sdk"`。独立站点引用构建后的 ES 模块。

## 客户端用法（优先 SDK）

```ts
import { createClient, OtpError } from "@open-twain-print/sdk";

const client = createClient({ baseUrl: "http://127.0.0.1:19876" });

const health = await client.health();
const devices = (await client.discover()).filter((d) => !d.discoveryOnly);
const stop = client.watch(
  () => { /* 再拉 HTTP 快照，不要把事件当最终状态 */ },
  (state) => {
    /* connecting | connected | degraded | disconnected */
  },
);

// 扫描：deviceId 必须用户选中的真机，不要省略（省略会落到 mock-01）
const scan = await client.scan({ deviceId, dpi, colorMode, paperSource, pageSize, format });
const pages = await client.pages(scan.jobId);
const blob = await client.page(scan.jobId, pages[0].pageId);

// 打印：仅 PDF
const print = await client.print(pdfBlob, {
  deviceId,
  paperTray,
  mediaSize: { widthMm: 210, heightMm: 297 },
  scaling: "none",
  offsetMm: { x: 0, y: 0 },
  copies: 1,
  duplex: false,
  color: true,
});

stop();
```

幂等：每次提交带 `Idempotency-Key`（SDK 不传则自生成）。**同一用户动作重试**必须显式传入同一个 key，且 PDF/参数完全一致。同键异体 → `409 idempotency.conflict`。响应丢失时先 `jobs` / `job` 核对，**不要自动换键**，**不要在 `unknown` 时自动再打一份**。

页面卸载：调用 `stop()`，`URL.revokeObjectURL` 释放预览。不要把扫描页、PDF、幂等键写入日志、URL、localStorage、埋点或错误上报。

### 设备与参数

- `discover()` 刷新列表；`devices()` 只读缓存。
- 仅 `canScan` / `canPrint` 且 `discoveryOnly !== true` 可提交。虚拟队列（FILE:、OneNote 等）只读纸型。
- 真机须用户明确选择，提交前建议二次确认（Mock 可跳过确认）。始终用返回的 `deviceId`，不要用 IP/驱动名代替。同一台扫描仪可能按 `twain` / `wia` / `escl` 分多条；同名机型优先选 `protocol: "escl"`（实时状态与 ADF），`twain`/`wia` 仅作本机驱动备选。
- 切换设备后丢掉旧 capabilities；切换扫描纸源后重载该源的 dpi / 色彩 / 纸型。
- 扫描纸型优先当前纸源的 `scanSources[].paperSizes`，不要把别的纸源自定义范围套过来。预置传名字或 `{ name }`，自定义传 `{ widthMm, heightMm }`，互斥。
- 打印 `mediaSize` 用毫米宽高；`offsetMm` 正方向右、下。布尔不要从字符串 `"false"` 乱转。
- Windows 打印 PDF：不超过 10 MiB、1–50 页、同尺寸竖版，页尺寸须匹配 `mediaSize`。`completed` = 已进系统队列或 macOS `lp` 成功，**仍须核对是否出纸**。缺纸等暂停后用 `resumePrint(jobId)`，不要新建任务。

### 事件与对账

WS 连上先 `ready`，业务事件：`scan.pageCompleted`、`scan.jobStatusChanged`、`print.jobStatusChanged`。状态以 `GET` 任务/页清单为准，按 `revision`、`pageId` 去重。`degraded` 时可用 HTTP 轮询；`disconnected` 需用户检查 Agent 后再 `watch`。

任务状态：`accepted` → `running` → `completed` | `cancelled` | `failed`；打印可 `paused`；崩溃或结果不明为 `unknown`。

取消：`cancel('scan'|'print', jobId)`。纸路已交出时可能 `job.notCancellable`（去系统打印队列看）。
删除终态记录：`deleteJob('scan'|'print', jobId)`，对应 `POST .../jobs/{jobId}/purge`；进行中任务返回 `job.notDeletable`。

## 不用 SDK 时的 HTTP / WS

基路径 `/api/v1`，仅本机。扫描/打印创建都要头 `Idempotency-Key`。

- `GET /health` `GET /version` `GET|POST /api/v1/update/*`（本机升级；业务站一般不用）
- `GET /devices` `POST /devices/discover`
- `GET /devices/{deviceId}/capabilities` `GET /devices/{deviceId}/status`
- `POST /scan/jobs` JSON → 202 `{ jobId, status, revision }`
- `POST /print/jobs` multipart 字段 `metadata`（JSON）+ `pdf`
- `GET|DELETE /{scan|print}/jobs` `/.../{jobId}`（DELETE 为取消）
- `POST /{scan|print}/jobs/{jobId}/purge`（删除已完成/已取消/失败记录）
- `GET /scan/jobs/{jobId}/pages` `/.../pages/{pageId}`（JPEG）
- `POST /print/jobs/{jobId}/resume`
- `WS /api/v1/events`（http→ws，https→wss）

扫描 JSON 形如 `{ "deviceId", "options": { dpi, colorMode, paperSource, pageSize, format, jpegQuality } }`。打印 metadata 形如 `{ "deviceId", "options": { paperTray, mediaSize, scaling, offsetMm, copies, duplex, color } }`。

不要调用 `/api/v1/mock/*`（控制台调试，不是业务 API）。

常见错误：`403 auth.forbidden`（非环回或 Host 不对）、`device.notFound` / `device.capabilityMismatch` / `device.discoveryOnly`、`idempotency.conflict`、`print.pageSizeMismatch`、`job.notResumable` / `job.notCancellable` / `job.notDeletable`。用 `OtpError.code` 展示给人，不要吞掉后自动重试打印。

## 业务编排（agent 必须做）

1. 健康检查失败 → 提示安装/启动本机服务，不要假装已扫描。
2. 扫描前：用户选设备、选纸源/DPI，确认纸已进 ADF/稿台。
3. 套印前：人工确认原卷已按顺序放入指定纸盒，再上传痕迹 PDF。
4. 卡纸/失败：展示已保存页，由人整理纸张后决定是否新任务（新幂等键）还是 resume。
5. 不要在服务端代理扫描图或打印 PDF 到公网，除非业务已有明确合规方案。

## 不要做的事

- 修改 OpenTwainPrint Agent/Core 来「打通」业务（本 skill 不是仓库开发指南）。
- 在 Node 服务端当本机打印机用。
- 把 Mock 设备当学校现场默认打印机。
- 静默改小纸型、改纸盒、丢掉 duplex/color。
- 为重试自动生成新的幂等键或再提交一份 PDF。
