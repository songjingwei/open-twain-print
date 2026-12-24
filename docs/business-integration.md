# HTTPS 业务站点接入 OpenTwainPrint Agent

## 运行示例

1. 按 [README](../README.md#开发与运行) 构建并启动本机 Agent。只用模拟试卷与测试 PDF。业务页面和 Agent 在同一台用户机器的浏览器中直接通信，服务器端请求 `127.0.0.1` 会访问服务器自己。
2. 把 [index.html](example/index.html)、[business.js](example/business.js) 和构建出的 `packages/sdk/dist/index.js` 放到受信任 HTTPS 站点的同一目录。以 JavaScript MIME 类型提供两个模块。直接用 `file://`、HTTP 业务页或沙箱化的 `null` 来源打开无法配对。示例的 `baseUrl` 指向默认 Mock 环回地址，可以在部署时改成已配置的 HTTPS Agent 地址。
3. 打开业务页，核对地址栏和页面上的来源。打开本机控制台 `http://127.0.0.1:19876/`，展开「业务站点授权」，输入精确的 `location.origin`，例如 `https://school.example:8443`。省略默认端口，保留非默认端口，不带尾斜线、路径、用户信息、通配符、查询或片段。勾选扫描或打印，核对确认框中的来源和权限后确认。
4. 只在刚核对过的业务页输入一次性码。浏览器若请求本地网络访问权限，仅对可信站点允许。页面按权限显示扫描和打印表单。选择标有「模拟」的设备，等能力加载后选择参数，按提示范围填写数字，打印时另外选择测试 PDF。提交后点「刷新任务」查看进度和扫描首页。「重新发现设备」会清除设备选择和设置。关闭本机控制台不影响业务页。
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

### 按设备能力设置每个任务

配对后用 `client.discover()` 刷新设备，`client.devices()` 只读当前列表。示例只允许明确支持当前功能的设备提交任务。获得打印权限后，还可在打印设备列表选择标有「只读队列」的设备查看纸型，`discoveryOnly` 队列不开放任务表单。真机必须由用户明确选中，提交前再确认。Windows 扫描仪的 `protocol` 可为 `twain`、`wia` 或 `escl`，同一台机器可按协议分别列出。使用返回的 `deviceId`，不要用 IP、驱动名或硬件编号代替。Windows 队列默认只读。Agent 可以用 `OTP_PRINT_QUEUE` 启用一个队列。仅 `canPrint: true` 且非只读的设备可以接收打印任务。真实队列使用 `paperTray: "default"`、`scaling: "none"` 和 `copies: 1`，显式传入纸盒以覆盖 SDK 的模拟设备默认值。PDF 必须为 1–50 页同尺寸竖版，所有页均须匹配 `mediaSize`。进入 Windows 执行阶段后请在系统队列管理作业。`completed` 表示 Windows 已接收，仍需核对实际出纸。

下面的 `ui` 代表业务项目的选择框和数字输入控件，`choose` 返回用户选中的原始值，`number` 按含端点的范围校验，质量和份数取整数。完整的浏览器实现见 [business.js](example/business.js)。切换设备时清空旧设置并丢弃迟到的能力响应。切换纸源时重新加载该源的 DPI、色彩和纸型，切换纸型或范围时清空自定义宽高。

#### 读取纸型与自定义范围

`scanSources[].paperSizes`、`scanPaperSizes` 和 `printPaperSizes` 使用同一结构，均为可选字段。

| 字段 | 业务端处理 |
| --- | --- |
| `sizes` | 逐项显示 `name` 和 `widthMm × heightMm`，保留同尺寸异名、厂商名称和小数精度。 |
| `customRanges` | 每项是一个独立可选范围。用户先选范围，再输入宽高，两轴必须同时满足该项。不要跨范围拼接最大值，也不要从预置尺寸推算范围。 |
| `source` | `mock` 为模拟设备，`esclScannerCapabilities` 表示按 eSCL 原始纸源范围筛选预设，`naps2ScanArea` 表示使用 NAPS2 扫描区域，`fallback` 是能力不足时的回退。`windowsDeviceCapabilities` 来自 Windows 驱动，`ipp` 来自设备 IPP 响应，`mixed` 表示多来源合并。 |
| `sources` | 可选。多来源打印队列用该数组保留各自的 `source`、`sizes`、`customRanges`。按来源分组展示，不能把同一物理尺寸的不同名称重复计作不同规格。 |

自定义宽高应是正的有限毫米数，上限为 `maxWidthMm`、`maxHeightMm`，可选下限为 `minWidthMm`、`minHeightMm`，均包含端点。若有 `stepWidthMm` 或 `stepHeightMm`，分别从对应下限起按步长输入，下限缺失时从零起算。未报告的下限和步长保持未知，不自行取整。没有预置也可使用明确提供的自定义范围。两者都为空时禁止提交。

扫描优先用所选纸源的 `paperSizes`，顶层 `scanPaperSizes` 和 `pageSizes` 可能是多源并集。不能把另一个纸源的自定义范围套到当前纸源。旧 Agent 仅有名称时，按 `source.pageSizes ?? caps.pageSizes` 选择，不推算毫米值。扫描预置传名称字符串或 `{name}`，自定义传 `{widthMm,heightMm}`，二者互斥。打印预置和自定义都只传 `{widthMm,heightMm}`。下例中的 `ui.pickSize` 让用户选择一项预置，或选择一项范围并按上述规则填写宽高，返回预置对象或用户填写的尺寸。

```js
const devices = (await client.discover()).filter(d => !d.discoveryOnly);
if (session.scan) {
  const device = await ui.choose("扫描设备", devices.filter(d => d.canScan));
  const caps = await client.capabilities(device.deviceId);
  const paperSource = await ui.choose("纸源", caps.scanSources?.map(s => s.paperSource) ?? caps.paperSources);
  const source = caps.scanSources?.find(s => s.paperSource === paperSource) ?? caps;
  const paper = source.paperSizes ?? (caps.scanSources?.length > 1 ? undefined : caps.scanPaperSizes);
  const selected = await ui.pickSize(
    paper?.sizes ?? (source.pageSizes ?? caps.pageSizes).map(name => ({ name })),
    paper?.customRanges ?? [],
  );
  const options = {
    deviceId: device.deviceId, paperSource,
    dpi: await ui.choose("DPI", source.dpi),
    colorMode: await ui.choose("色彩模式", source.colorModes),
    pageSize: "name" in selected ? { name: selected.name } : selected,
    format: await ui.choose("格式", caps.formats),
  };
  if (caps.jpegQualityRange) options.jpegQuality = await ui.number("JPEG 质量", caps.jpegQualityRange);
  if (device.mock || await ui.confirmDevice(device)) await client.scan(options);
}
```

纸源可能包括平板 `flatbed`、单面进纸 `feeder` 和双面进纸 `duplex`。双面扫描用 `paperSource` 指定，打印另用布尔值 `duplex`。只使用设备公布的组合。当前 Mock 扫描使用 `feeder` 和 JPEG，可选 150/300 DPI、灰度或彩色，JPEG 质量 1–100。Mock 扫描与打印提供多种命名纸型（如 A3、A4、A5），也可输入宽 50–297 mm、高 50–420 mm 的自定义尺寸，实际以能力响应为准。真机不接受 `mockPages`、`mockScenario` 和 `mockFaultPage`。中途失败或取消后，先核对已保存的页面和纸张位置，再决定是否重新进纸。

```js
if (session.print) {
  const device = await ui.choose("打印设备", devices.filter(d => d.canPrint));
  const caps = await client.capabilities(device.deviceId);
  const p = caps.printOptions;
  if (!p || !caps.paperTrays?.length) throw new Error("缺少打印能力，请检查设备和 Agent 版本");
  const paper = caps.printPaperSizes;
  const { widthMm, heightMm } = await ui.pickSize(paper?.sizes ?? p.mediaSizes, paper?.customRanges ?? []);
  const options = {
    deviceId: device.deviceId,
    paperTray: await ui.choose("纸盒", caps.paperTrays),
    mediaSize: { widthMm, heightMm },
    scaling: await ui.choose("缩放", p.scalingModes),
    offsetMm: { x: await ui.number("水平偏移", p.offsetMm), y: await ui.number("垂直偏移", p.offsetMm) },
    copies: await ui.number("份数", p.copies),
    duplex: await ui.choose("双面", p.duplex),
    color: await ui.choose("彩色", p.color),
  };
  const pdf = await ui.selectPdf();
  if (device.mock || await ui.confirmDevice(device)) await client.print(pdf, options);
}
```

`mediaSize` 传 `{widthMm,heightMm}`，`offsetMm` 的两轴都用毫米，正方向为右、下。保留数字和布尔类型，尤其不要将字符串 `"false"` 直接转成布尔值。Mock 打印支持 `byPassTray` / `tray-1`、`none` / `fit`、每轴 −10 至 10 mm、1–99 份、单双面和彩色或黑白。Mock 校验参数并保存原 PDF，无法验证实际缩放、偏移、出纸或套印精度。

#### 只读队列与兼容性

在具有打印权限的会话中，单独从 `await client.devices()` 过滤 `d.discoveryOnly`，用户选择后按需调用 `await client.capabilities(d.deviceId)`。只展示 `printPaperSizes`，不要因为有纸型就启用打印。Windows 驱动返回的纸型和设备 IPP 报告的纸型可能不同。对绑定了 IPP/IPPS URI 的端口，或能通过 WSD 端口 UUID 找到设备局域网地址的队列，查询能力时 Agent 还会只读请求 IPP `Get-Printer-Attributes`。示例优先展示 `printPaperSizes.sources` 中的各组原始数据，单一来源直接展示 `printPaperSizes`。某一来源失败、超时或不可用时，仍显示另一来源，均不可用时可能省略该字段。`customRanges: []` 表示该来源未确认自定义范围，即使驱动报告最小和最大纸张也不能据此开放自定义输入。

设置仅对本次任务生效。旧 Agent 可省略 `jpegQualityRange` 或 `printOptions`，示例在缺少质量范围时沿用 SDK 默认质量，缺少打印能力时停用参数化打印。旧调用 `client.scan({})` 和 `client.print(pdf, {})` 仍使用 `mock-01`。扫描默认 300 DPI、灰度、`feeder`、A4、JPEG 质量 85，未指定设备时 SDK 发送模拟页数 3。打印默认 `byPassTray`、A4、`none`、零偏移、1 份、单面彩色。显式选设备后仍要按能力填写选项，默认值未必受该设备支持。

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
