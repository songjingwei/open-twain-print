# HTTPS 业务站点接入 OpenTwainPrint Agent

## 运行示例

1. 按 [README](../README.md#开发与运行) 构建并启动本机 Agent。只用模拟试卷与测试 PDF。业务页面和 Agent 在同一台用户机器的浏览器中直接通信，服务器端请求 `127.0.0.1` 会访问服务器自己。
2. 把 [index.html](example/index.html)、[business.js](example/business.js) 和构建出的 `packages/sdk/dist/index.js` 放到受信任 HTTPS 站点的同一目录。以 JavaScript MIME 类型提供两个模块。直接用 `file://`、HTTP 业务页或沙箱化的 `null` 来源打开无法配对。示例的 `baseUrl` 指向默认 Mock 环回地址，可以在部署时改成已配置的 HTTPS Agent 地址。
3. 打开业务页，核对地址栏和页面上的来源。打开本机控制台 `http://127.0.0.1:19876/`，展开「业务站点授权」，输入精确的 `location.origin`，例如 `https://school.example:8443`。省略默认端口，保留非默认端口，不带尾斜线、路径、用户信息、通配符、查询或片段。勾选扫描或打印，核对确认框中的来源和权限后确认。
4. 只在刚核对过的业务页输入一次性码。浏览器若请求本地网络访问权限，仅对可信站点允许。看到「事件已连接」后，可扫描一页，刷新任务并查看首页，或选择测试 PDF 模拟打印。没有对应权限的按钮会禁用。关闭本机控制台不影响业务页。
5. 在本机点击「修改权限 / 重新配对」，调整并重新确认，或点击「撤销」并确认。观察旧页面停止重连。即使权限不变，重新发码也会使该来源的旧码和旧会话失效。控制台隐藏配对码只影响显示。需要作废时请撤销或重新发码。

## 在业务项目中使用

工作区项目可导入 `@open-twain-print/sdk`。独立站点用上面的 ES 模块。Agent 地址由部署者固定，禁止从查询参数、跳转目标或 `postMessage` 读取。SDK 接受 HTTP(S) 环回来源 `127.0.0.1`、`localhost` 和 `[::1]`，实际主机须与监听及证书匹配。

```ts
import { createClient, OtpError } from "@open-twain-print/sdk";

export async function connect(input: HTMLInputElement, show: (message: string) => void) {
  const client = createClient({ baseUrl: "https://127.0.0.1:19876", console: false });
  const code = input.value.trim();
  input.value = "";
  try {
    const session = await client.pair(code);
    const devices = await client.devices();
    const stop = client.watch(
      () => show("任务有变化，请刷新任务快照"),
      state => {
        if (state === "unauthorized") show("授权失效，请重新配对");
        if (state === "disconnected") show("连接中断，请检查服务和授权后手动重连");
      },
    );
    return { client, session, devices, stop };
  } catch (error) {
    show(error instanceof OtpError && error.isUnauthorized()
      ? "请核对站点授权与一次性码"
      : "请检查本机服务、证书和浏览器网络权限");
  }
}
```

`pair` 返回 `{origin,scan,print,expiresAt}`。SDK 只在该实例内存中保存 Bearer，不向业务回调或返回对象提供令牌。不要记录配对请求或响应、请求头、WS 首帧、扫描页、PDF 和幂等键，不要将这些值放入 URL、浏览器存储、埋点或错误报告。SDK 的 HTTP 请求禁用自动跳转、缓存和 Cookie。自定义 `fetch`、页面脚本、Service Worker 和浏览器扩展都可能读取敏感内容，必须可信。退出页面时调用 `stop()` 并释放客户端、文件与预览 URL。停止订阅不会撤销授权。

### 使用真实扫描仪

示例页面固定使用模拟设备。业务系统接入 Windows 扫描仪时，调用 `await client.discover()` 刷新列表，让用户从 `!device.mock && device.canScan && !device.discoveryOnly` 的设备中选择。`protocol` 可为 `twain`、`wia` 或 `escl`。同一台机器的不同协议会分别列出。请使用返回的 `deviceId`，不要把 IP 地址、驱动名称或硬件编号当成设备 ID。

通过 `await client.capabilities(deviceId)` 获取能力。若返回 `scanSources`，请在所选 `paperSource` 对应条目内选择 `dpi` 和 `colorModes`，避免把平板和自动进纸器的能力混用。没有可用组合时请刷新设备，检查驱动和连接。下面的调用仅适用于用户已选择并确认支持 300 DPI 灰度的自动进纸器。

```ts
const job = await client.scan({
  deviceId,
  paperSource: "feeder",
  dpi: 300,
  colorMode: "grayscale",
  pageSize: "A4",
  format: "jpeg",
  jpegQuality: 85,
});
```

平板使用 `flatbed`。真实扫描不接受 `mockPages`、`mockScenario` 和 `mockFaultPage`。作业中途失败或取消后，先核对已保存的页面和纸张位置，再决定是否重新进纸。

按业务操作调用 `client.scan(options)` 或 `client.print(pdf, options)`。每次创建任务都有幂等键。一次操作需要重试时显式保留同一键并传给 `scan(options, key)` 或 `print(pdf, options, key)`，保持参数和文件完全一致。响应丢失先核对任务，结果未知时勿自动重印。事件只提示变更，初连、恢复和漏事件时用 `jobs(kind)`、`job(kind, jobId)`、`pages(jobId)` 核对。使用 `page(jobId, pageId)` 带鉴权下载 Blob，预览结束用 `URL.revokeObjectURL` 释放。

## 授权、过期与重连

接口见[技术设计 §4](technical-design.md#4-接口与事件)。浏览器自动发送 Origin。跨站配对只发 `{code}`，后续 HTTP 包括健康检查和 WS 换票只用 Bearer 鉴权。WS 每次先换新票，连接 `/api/v1/events` 后首帧只发 `{ticket}`，收到 `ready` 才消费业务事件。

| 现象 | 处理 |
| --- | --- |
| `401` | 凭证缺失、错误或过期。受保护的业务请求返回 401 时 SDK 清除会话并停止关联订阅。重新发码配对。 |
| `403` | 来源或操作被拒。检查权限，单项业务操作被拒不代表另一权限也失效。 |
| 换票 `401/403` 或 WS `4401` | `watch` 报 `unauthorized` 并停止。重新配对成功后重新调用 `watch`。 |
| `degraded` | 连接异常，SDK 退避恢复。业务端用 HTTP 核对任务，遇到授权拒绝停止轮询。 |
| `disconnected` | 跨站连接连续失败达到 3 次，停止自动重试。撤销后 CORS 可能使浏览器只报告网络错误。核对授权和服务后手动 `watch` 或重新配对。同源控制台的网络故障仍持续退避恢复。 |

授权表保存在 Agent 数据目录的 `origins.json`，配对码和会话重启失效。默认码有效 300 秒，会话有效 1800 秒，`OTP_CODE_SECONDS` 与 `OTP_SESSION_SECONDS` 可调，实际以接口返回的 ISO UTC `expiresAt` 为准。刷新业务页面后没有持久化令牌，需要新码。权限按来源隔离，同一来源的所有路径和账号共享该主体，重新授权可能再次读到该来源的历史任务。撤销不能收回已下载文件，也不会取消已提交的作业。站点须自行完成用户身份、业务数据隔离及 XSS 防护。本机确认框防止误操作，无法阻止本机进程仿造请求或读取磁盘。

## 现场网络与证书

默认 `http://127.0.0.1:19876` 和 `ws://` 只用于联调。生产跨站要求 HTTPS 业务站和 HTTPS/WSS 环回 Agent。可通过 Kestrel 环境变量配置 `Kestrel__Endpoints__Https__Url=https://127.0.0.1:19876`、`Kestrel__Endpoints__Https__Certificate__Path`（PFX 路径）和 `Kestrel__Endpoints__Https__Certificate__Password`（通过受保护配置注入）。证书须受目标浏览器信任，SAN 覆盖所用 IP 或主机名。保留环回绑定，用新地址打开控制台并同步修改 SDK 地址。SDK 自动选择 `wss:`。

即便 CORS 预检成功，混合内容策略、本地网络访问权限、企业策略、代理、证书或业务页 CSP 仍可能阻止 HTTP 或 WS。检查站点权限，确保 `connect-src` 允许实际 Agent 的 HTTP(S) 和 WS(S) 来源，图像预览需要 `img-src blob:`。不要关闭浏览器安全检查或放宽到任意来源。在目标 Windows 和浏览器版本上分别验证首次授权、扫描下载、上传、事件、撤销、离线恢复及到期。Mock 联调不替代生产环境验收。
