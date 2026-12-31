# 业务站点接入 OpenTwainPrint Agent

产品范围与任务语义见 [overview.md](overview.md)。Agent 默认 `http://127.0.0.1:19876`：用 HTTP 提交扫描/打印并以快照为准；用 WebSocket `/api/v1/events` 收通知。

## 运行示例

1. 按 [building.md](building.md) 构建并启动本机 Agent（默认监听 `http://127.0.0.1:19876`）。业务页面和 Agent 在同一台用户机器的浏览器中直接通信，服务器端请求 `127.0.0.1` 会访问服务器自己。
2. 把 [index.html](example/index.html)、[business.js](example/business.js) 和构建出的 `packages/sdk/dist/index.js` 放到业务站点（或本地静态服务）的同一目录，以 JavaScript MIME 类型提供两个模块。若 Agent 启用了 HTTPS，请同步将示例中的 `baseUrl` 改为 `https://127.0.0.1:19876`。
3. 打开业务页，点击「连接本机服务」。浏览器若请求本地网络访问权限，请对可信站点允许。连接成功后页面会自动发现设备、建立事件订阅并拉取任务列表。
4. 选择设备并等待能力加载完成后设置参数；打印时另外选择测试 PDF。提交后可点「刷新任务」查看进度和扫描首页。「重新发现设备」会清除当前设备选择和设置。关闭本机控制台不影响业务页和后台任务。

## 在业务项目中使用

工作区项目可导入 `@open-twain-print/sdk`，独立站点可直接引用构建后的 ES 模块。Agent 地址应由部署者固定，禁止从查询参数、跳转目标或 `postMessage` 动态读取。SDK 仅接受 HTTP(S) 环回来源（`127.0.0.1`、`localhost` 和 `[::1]`），实际主机须与监听地址及证书匹配。

```ts
import { createClient, OtpError } from "@open-twain-print/sdk";

export async function connect(show: (message: string) => void) {
  const client = createClient({ baseUrl: "http://127.0.0.1:19876" });
  try {
    const health = await client.health();
    const devices = await client.discover();
    const stop = client.watch(
      () => show("任务有变化，请刷新任务快照"),
      (state) => {
        if (state === "degraded") show("连接中断，正在自动重连…");
        if (state === "disconnected") show("连接已断开，请检查本机服务后手动重连");
      },
    );
    return { client, health, devices, stop };
  } catch (error) {
    show(
      error instanceof OtpError
        ? `请求失败（${error.code}）：${error.message}`
        : "请检查本机服务是否已启动、证书和浏览器本地网络权限",
    );
  }
}
```

不要将扫描页、PDF 内容和幂等键写入日志、URL、浏览器存储、埋点或错误报告。SDK 的 HTTP 请求禁用自动跳转、缓存和 Cookie。退出页面时调用 `stop()` 并通过 `URL.revokeObjectURL` 释放预览 URL。

### 按设备能力设置每个任务

用 `client.discover()` 刷新设备列表，`client.devices()` 只读当前缓存列表。仅 `canScan: true` / `canPrint: true` 且 `discoveryOnly !== true` 的设备可以提交对应任务；虚拟打印队列（如 `FILE:`、OneNote 等）保持 `discoveryOnly: true`，仅可查看纸型。真机必须由用户明确选中，提交前建议二次确认。

Windows 扫描仪的 `protocol` 可为 `twain`、`wia` 或 `escl`，同一台设备可能按协议分别列出；请始终使用返回的 `deviceId`，不要用 IP、驱动名或硬件编号代替。Windows 非虚拟打印队列默认开放 PDF 静默打印，支持查询并选择驱动纸盒（`paperTrays`）。Windows 打印 PDF 限制为不超过 10 MiB、1–50 页。`scaling: "none"` 要求每页与所选竖向 `mediaSize` 在两轴上均相差不超过 0.5 mm。`fit` 将每页等比居中到纸张，边缘仍可能受不可打印区域影响。Windows 300 DPI 渲染的纸型上限为宽 450 mm、高 600 mm，驱动未应用请求尺寸时会在送印前返回 `device.capabilityMismatch`。进入 Windows 打印队列后请在系统队列管理作业，`completed` 表示系统已接收，仍需核对实际出纸。

#### 局域网打印机直印（未发布）

Windows 与 macOS 的 `client.discover()` 同时返回系统队列和通过 IPP 验证的网络设备。v0.1.1 尚无独立的网络发现入口。手动添加地址在本机办公界面完成，SDK 提交作业只使用 `deviceId`。不要把用户提供的 URL 填入纸盒或设备 ID。

- 设备可选字段 `relatedDeviceId` 指向同一地址上唯一匹配的 eSCL 或 IPP 设备。可用它提供切换入口，切换后重新查询目标的能力并由用户确认。不能跨设备复用纸盒、扫描参数或校准记录。
- 直印使用 `printOptions.mediaSizes`、`paperTrays`、`duplexEdges` 等实际返回值。当前只支持 `scaling: "none"` 和 `offsetMm: { x: 0, y: 0 }`。自动纸盒使用 `auto`。需毫米偏移或驱动控制时请选择已校准的系统队列。
- 直印绕过系统队列。普通 IPP 传输未加密，IPPS 校验证书。设备无法直印时可能标为 `discoveryOnly`，无法读取 IPP 属性时可能不在列表中。[地址格式、设备条件与排查](faq.md#没有安装系统打印机能直接打印吗)

#### 自动选纸与独立纸盒

用 `paperTrays` 的原始值提交。驱动报告自动选纸时只列一个自动项，未报告时 `default` 表示跟随驱动设置。手动送纸是独立纸路。旧版保存的 `default` 预设若无法匹配，请重新选择纸盒并保存，原有偏移不会自动转给另一条纸路。

Windows 队列只提供自动或手送时，Agent 会尝试从队列绑定的 IPP、IPPS 或 WSD 设备查询编号纸盒。`ipp:tray-1` 等值表示 **IPP 直印**，界面应明确提示用户该选项绕过 Windows 队列及其计费、安全打印等规则。普通 IPP 含 WSD 推导出的 IPP 连接使用未加密的局域网传输。需要队列管控时请安装可直接选纸盒的厂商驱动。不能把直印作为默认纸盒。

使用直印前请重新读取当前设备能力。Agent 在发送 PDF 前核对设备标识、纸盒和 `Validate-Job` 结果，失败时不自动改选其他纸盒。`completed` 只表示打印机接受了任务，请在设备上检查出纸。结果未知时不要自动重印。

下面的 `ui` 代表业务项目的选择框和数字输入控件，完整浏览器实现见 [business.js](example/business.js)。切换设备时清空旧设置并丢弃迟到的能力响应；切换纸源时重新加载该源的 DPI、色彩和纸型；切换纸型或范围时清空自定义宽高。

#### 读取纸型与自定义范围

`scanSources[].paperSizes`、`scanPaperSizes` 和 `printPaperSizes` 使用同一结构，均为可选字段。

| 字段 | 业务端处理 |
| --- | --- |
| `sizes` | 逐项显示 `name` 和 `widthMm × heightMm`，保留同尺寸异名、厂商名称和小数精度。 |
| `customRanges` | 每项是一个独立可选范围。用户先选范围再输入宽高，两轴必须同时满足该项，不要跨范围拼接或从预置尺寸推算。 |
| `source` | `mock` 为模拟设备，`esclScannerCapabilities` 表示按 eSCL 原始纸源范围筛选预设，`naps2ScanArea` 表示使用 NAPS2 扫描区域，`fallback` 是能力不足时的回退；`windowsDeviceCapabilities` 来自 Windows 驱动，`ipp` 来自设备 IPP 响应，`mixed` 表示多来源合并。 |
| `sources` | 可选。多来源打印队列用该数组保留各自的 `source`、`sizes`、`customRanges`，按来源分组展示。 |

自定义宽高应为正的有限毫米数，上限为 `maxWidthMm`、`maxHeightMm`，可选下限为 `minWidthMm`、`minHeightMm`（均含端点）。若有 `stepWidthMm` 或 `stepHeightMm`，分别从对应下限起按步长输入（下限缺失时从零起算）。预置和自定义范围均为空时禁止提交。

扫描优先使用所选纸源的 `paperSizes`（顶层 `scanPaperSizes` 和 `pageSizes` 可能是多源并集，不能把另一纸源的自定义范围套到当前纸源）。扫描预置传名称字符串或 `{ name }`，自定义传 `{ widthMm, heightMm }`，二者互斥；打印预置和自定义都传 `{ widthMm, heightMm }`。

```js
const devices = (await client.discover()).filter((d) => !d.discoveryOnly);

// 扫描
const scanner = await ui.choose("扫描设备", devices.filter((d) => d.canScan));
const scanCaps = await client.capabilities(scanner.deviceId);
const paperSource = await ui.choose(
  "纸源",
  scanCaps.scanSources?.map((s) => s.paperSource) ?? scanCaps.paperSources,
);
const source = scanCaps.scanSources?.find((s) => s.paperSource === paperSource) ?? scanCaps;
const scanPaper = source.paperSizes ?? (scanCaps.scanSources?.length > 1 ? undefined : scanCaps.scanPaperSizes);
const selectedScanSize = await ui.pickSize(
  scanPaper?.sizes ?? (source.pageSizes ?? scanCaps.pageSizes).map((name) => ({ name })),
  scanPaper?.customRanges ?? [],
);
const scanOptions = {
  deviceId: scanner.deviceId,
  paperSource,
  dpi: await ui.choose("DPI", source.dpi),
  colorMode: await ui.choose("色彩模式", source.colorModes),
  pageSize: "name" in selectedScanSize ? { name: selectedScanSize.name } : selectedScanSize,
  format: await ui.choose("格式", scanCaps.formats),
};
if (scanCaps.jpegQualityRange) {
  scanOptions.jpegQuality = await ui.number("JPEG 质量", scanCaps.jpegQualityRange);
}
const controls = scanCaps.scanControls;
if (controls && paperSource !== "flatbed") {
  // 仅在用户要求限量时传入正整数，留空则按原行为扫描。
  const limit = await ui.optionalNumber("最多保存面数", controls.pageLimit);
  if (limit != null) scanOptions.pageLimit = limit;
}
if (controls?.brightness) scanOptions.brightness = await ui.number("亮度", controls.brightness);
if (controls?.contrast) scanOptions.contrast = await ui.number("对比度", controls.contrast);
if (scanner.mock || (await ui.confirmDevice(scanner))) {
  await client.scan(scanOptions);
}
```

纸源可能包括平板 `flatbed`、单面进纸 `feeder` 和双面进纸 `duplex`。双面扫描用 `paperSource` 指定，打印另用布尔值 `duplex`。中途失败或取消后，请先核对已保存页面和纸张位置，再决定是否重新进纸。

#### 批量扫描与套印

按 `scanControls` 中的范围或开关决定是否发送下列可选字段。旧 Agent 未声明时省略，避免未知字段校验失败。

| 字段 | 语义 |
| --- | --- |
| `pageLimit` | 最多保存的图像面数，真机 1–1000，模拟设备 1–50。界面的 0 表示省略字段。双面每张通常产生两面，跳过空白页后按保留下来的面计数。达到上限会结束读取并请求取消设备扫描，进纸器可能已经预取纸张。若需精确控制物理张数，请只放入目标批次。 |
| `brightness`、`contrast` | NAPS2 扫描后处理，整数 −1000 至 1000，默认 0。 |
| `autoDeskew`、`autoCrop`、`skipBlankPages` | 布尔值，默认关闭。原卷套印建议保持关闭，防止坐标变化或正反面错配。启用过滤且未返回图像时错误码为 `scan.noPagesKept`，请同时检查进纸情况。 |

模拟扫描只模拟进纸与保存面数，图像增强需在真机路径验证。`maxPages` 是已有能力字段，不能作为真机任务参数使用。

```js
// 打印
const printer = await ui.choose("打印设备", devices.filter((d) => d.canPrint));
const printCaps = await client.capabilities(printer.deviceId);
const p = printCaps.printOptions;
if (!p || !printCaps.paperTrays?.length) {
  throw new Error("缺少打印能力，请检查设备和 Agent 版本");
}
const printPaper = printCaps.printPaperSizes;
const { widthMm, heightMm } = await ui.pickSize(
  printPaper?.sizes ?? p.mediaSizes,
  printPaper?.customRanges ?? [],
);
const printOptions = {
  deviceId: printer.deviceId,
  paperTray: await ui.choose("纸盒", printCaps.paperTrays),
  mediaSize: { widthMm, heightMm },
  scaling: await ui.choose("缩放", p.scalingModes),
  offsetMm: {
    x: await ui.number("水平偏移", p.offsetMm),
    y: await ui.number("垂直偏移", p.offsetMm),
  },
  copies: await ui.number("份数", p.copies),
  duplex: await ui.choose("双面", p.duplex),
  color: await ui.choose("彩色", p.color),
};
if (printOptions.duplex && p.duplexEdges?.length) {
  printOptions.duplexEdge = await ui.choose("翻转方式", p.duplexEdges);
}
const pdf = await ui.selectPdf();
if (printer.mock || (await ui.confirmDevice(printer))) {
  await client.print(pdf, printOptions);
}
```

`duplexEdge` 仅在 `duplex: true` 时可传。`longEdge` 为长边翻转，`shortEdge` 为短边翻转。省略时沿用长边，遇到仅支持短边的队列须显式选择短边。原卷套印请使用 `scaling: "none"`，先试印并核对翻边、偏移和页序。

`mediaSize` 传 `{ widthMm, heightMm }`，`offsetMm` 两轴均用毫米（正方向为右、下）。请保留数字与布尔类型，不要将字符串 `"false"` 直接转为布尔值。

#### 本机客户端的快捷预设与校准记录

桌面端打开「打印」，点击「选择文件」或将 PDF、JPG、PNG 拖入预览区。选择打印机后可调整份数、纸张、彩色和双面。点击「更多打印设置」可选页码、纸盒、方向、缩放和预设。普通打印不应用套印偏移。

要把批注印回原卷，请先从打印页右侧进入「原卷套印」，再选择仅含批注的 PDF。确认纸型、进纸方向、打印面和页序后再提交。先用空白纸完成[偏移标定](overprint-calibration.md)。

Web 控制台和桌面端的预设只填入参数，用户仍需点击开始按钮。默认扫描预设使用 300 DPI、JPEG 质量 90、不限制保存面数，关闭裁切、纠偏和空白页过滤，亮度和对比度归零。请按实际纸张数量进纸。

| 预设 | 设置 |
| --- | --- |
| A4 单面作业 | 单面进纸、灰度、A4 |
| A3 双面试卷 | 双面进纸、灰度、A3 |
| 答题卡 | 单面进纸、黑白、A4。浅色铅笔建议先试扫，必要时改灰度 |
| 原卷红笔套印 | 当前纸盒和纸型、原尺寸、单面、彩色、1 份，偏移归零。桌面端同时使用纵向、每张 1 页。请提供只含红色批注的 PDF，客户端不自动改色或去除底图 |

打开「管理预设」，输入不重复的名称并选择「另存当前」。先应用再调整参数，使用「覆盖」更新原记录。「复制」保留原预设的参数，只采用输入的新名称。导入和恢复默认会整体替换当前组，建议先导出。扫描和打印分组独立，应用时若设备不支持某项参数，当前设置保持不变。打印预设只保存纸型、纸盒、份数、色彩、缩放和翻边，不含文件、页码或校准值。应用打印预设会将偏移归零，桌面端同时恢复纵向、每张 1 页。

试印并核对后，使用「保存」将 X/Y 偏移写入本机 Agent 的 `config/calibrations.json`。每个队列、驱动名、纸盒、毫米尺寸和单双面翻边组合保存一组值，再次保存会覆盖。更换文件或纸路后请重新「读取并应用」。归零只清除本次偏移，删除会移除保存记录。若使用默认纸盒或打印队列改绑了设备，先重新试印核对。校准记录不含 PDF、学生信息或扫描页，也不随任务过期清理。

本机管理操作使用 `POST /api/v1/print/calibrations/{read|save|delete}`，要求同源控制台或本机客户端、`X-OTP-Local: 1` 和 JSON 格式的打印 metadata。请求使用 `scaling: "none"`，响应包含 `found`、`x`、`y`。该接口不启动打印。业务站仍通过打印参数 `offsetMm` 指定最终偏移，Agent 不会隐式叠加任何已存校准值。

#### 配置文件与迁移

在 `OTP_DATA_DIR` 指向的数据目录下，Agent 首次访问时生成 `config/scan-presets.json`、`config/print-presets.json` 和 `config/calibrations.json`。两个客户端共用同一份配置，其他窗口保存后点击「刷新预设」即可重新加载。任务、页序、幂等记录仍保存在 `otp.db`。旧版 `print_offsets` 表在校准文件和备份均不存在时只读导入，保留旧表以便回退。不要同时删除校准文件和备份，否则会再次导入旧记录。

每组预设是 UTF-8 JSON，文件上限 1 MiB，最多 100 项。名称最多 40 个字符，组内名称和 ID 各自唯一。可从客户端导出后编辑，换机导入后请重新验证设备纸型、纸盒和校准。示例是仅含一个预设的扫描配置。

```json
{
  "version": 1,
  "kind": "scan",
  "presets": [
    {"id":"weekly", "name":"周测", "paperSource":"feeder", "pageSize":"A4", "dpi":300, "colorMode":"grayscale", "jpegQuality":90}
  ]
}
```

本机 `POST /api/v1/presets/{scan|print}/{read|replace|reset}` 使用与校准相同的访问限制。读取提交 `{}`，响应含 `revision` 和 `config`。替换提交两者，恢复默认只需提交 `revision`。旧版本写入返回 409，请刷新后重新编辑。导出只含 `config`。写入时 Agent 在同目录生成临时文件并原子替换，上一份保留为 `.bak`。若 JSON 语法损坏且备份有效，会将损坏文件留作 `.invalid` 并恢复备份。版本或字段不受支持时拒绝加载，请修正文件后刷新。手动编辑数据目录前请先停止 Agent，避免与客户端写入冲突。

#### 只读队列与兼容性

对于 `d.discoveryOnly === true` 的只读设备，可按需调用 `client.capabilities(d.deviceId)` 展示 `printPaperSizes`（优先按 `printPaperSizes.sources` 分组），不要因为存在纸型就开放提交。对于绑定了 IPP/IPPS URI 或可通过 WSD 端口 UUID 定位局域网地址的队列，Agent 会只读查询 IPP `Get-Printer-Attributes`。

按业务操作调用 `client.scan(options)` 或 `client.print(pdf, options)`。每次提交均带 `Idempotency-Key`；同一操作确需重试时请显式传入同一个键 `scan(options, key)` / `print(pdf, options, key)` 并保持参数和文件完全一致。响应丢失时先调用 `jobs(kind)` / `job(kind, jobId)` 核对状态，结果未知时切勿盲目重印。事件仅作变更通知，初连、恢复或漏事件时以 `jobs(kind)`、`job(kind, jobId)`、`pages(jobId)` 为准，使用 `page(jobId, pageId)` 下载扫描页 Blob。

## 连接、心跳与重连

Agent 仅接受本机环回请求（`127.0.0.1`、`localhost`、`[::1]`），默认对跨站请求返回 CORS 头并支持 `Access-Control-Allow-Private-Network: true`。WebSocket 直连 `/api/v1/events`，服务端建连后立即下发 `{"type":"ready"}`，随后进入应用层 `ping` / `pong` 心跳。

| 状态 / 现象 | 说明与处理 |
| --- | --- |
| `connecting` | 正在建立或重建 WS 连接。 |
| `connected` | 已收到 `ready`，事件通道与心跳正常。 |
| `degraded` | 连接中断或心跳超时，SDK 正在指数退避重连（最长 30 秒带抖动）；业务端可用 HTTP 轮询核对任务。 |
| `disconnected` | 连接已停止，核对本机 Agent 运行状态后手动重新调用 `watch`。 |
| `403` (`auth.forbidden`) | 非环回访问或 `Host` 头不匹配监听端口。 |
| `409` (`idempotency.conflict`) | 同一 `Idempotency-Key` 提交了不同参数或不同文件，须先查询确认再由人工决定是否换键。 |

页面从后台切回前台、窗口重新获焦或从 bfcache 恢复时，SDK 会自动执行一次合并的 `/api/v1/health` 探测与 `pong` 校验，避免系统休眠或标签页冻结导致的假在线。

## 现场网络与证书

默认 `http://127.0.0.1:19876` 和 `ws://` 可用于本地和 HTTP 站点联调。若生产业务站为 HTTPS，浏览器混合内容策略通常要求本机 Agent 同步启用 HTTPS/WSS。可通过 Kestrel 环境变量配置：

- `Kestrel__Endpoints__Https__Url=https://127.0.0.1:19876`
- `Kestrel__Endpoints__Https__Certificate__Path`（PFX 证书路径）
- `Kestrel__Endpoints__Https__Certificate__Password`（通过受保护配置注入）

证书须受目标浏览器信任且 SAN 覆盖所用环回地址；SDK 会根据 `baseUrl` 自动选择 `wss:`。同时检查业务页 CSP，确保 `connect-src` 允许实际 Agent 的 HTTP(S) 和 WS(S) 来源，图像预览需要 `img-src blob:`。在目标 Windows 10 x64 与浏览器版本上实测扫描、下载、打印上传、事件重连与休眠恢复后再交付。
