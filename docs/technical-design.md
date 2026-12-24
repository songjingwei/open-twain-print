# OpenTwainPrint 技术设计

> **演进说明**：本文档为 v0.1 原始评审稿，保留作为架构与验收基线。当前实现相比本稿已做以下精简：移除了跨站配对码、Bearer Token 与 WS 一次性换票（改为仅本机环回直连并默认允许跨站 CORS），并默认开放非虚拟 Windows 打印队列的 PDF 静默打印与真实纸盒选择。最新接口与接入方式请以 [README.md](../README.md) 和 [docs/business-integration.md](business-integration.md) 为准。

v0.1 评审稿。首版唯一交付与验收平台为 **Windows 10 x64**，发布目标运行时标识 `win-x64`。

| 类别 | 内容 |
| --- | --- |
| 硬性要求 | 首版仅在 Windows 10 64 位上交付与签收本机用户进程（C# / .NET 10），与仅回环监听架构一致。不构成已在任一具体构建号或学校镜像上验证完成的承诺。 |
| 已选 | 教育业务自建 OCR、批阅、卷面对应、痕迹 PDF 与编排。本服务只做本机扫描打印与任务观测。C# .NET 10 用户会话常驻。NAPS2.Sdk + SkiaSharp。纯 TS SDK。SolidJS + Vite 控制台静态资源随包。SQLite 与本机临时文件。网络设备优先 eSCL 与 IPP 类能力。 |
| 建议首版 | 首台验收基线建议 Windows 10 22H2 x64（内部版本 19045），仅便于实测对标，非文档承诺的最低系统版本。学校现场具体 Win10 版本与 LTSC 等变体在实测中记录。HTTP 命令与查询，WebSocket 通知，HTTP 快照权威。扫描 `POST` 提交 JSON，页从设备取回后落盘供 `GET` 下载。打印仅 multipart 上送 PDF。受理即持久化并返回 jobId。默认仅监听回环，跨站经配对授权。无托盘，登录自启。关浏览器控制台不中断已提交任务。 |
| 待实测 | 目标复合机纸盒与 ADF 组合、套准公差、打印机 `document-format-supported` 是否含 `application/pdf` 且实测可印、无人回送、休眠与浏览器冻结下的连接恢复、LGPL 替换库与发行义务、Windows 10 在各校终端上的 .NET 10 可安装性与驱动组合。 |

## 1. 目标与边界

教育系统负责试卷 OCR、批阅、学生卷与原卷对应、生成仅含批阅痕迹的 PDF 及老师侧业务编排，上述能力归属业务系统，本服务不重复实现。OpenTwainPrint 提供通用、可重复的扫描、打印与作业状态查询，供业务在确认流程与人机步骤完成后调用。

普通复合机上 ADF 扫描出口与打印纸盒相互独立。即便正常流程，也需要人工将整叠原卷按约定顺序与正面方向放入指定纸盒，业务侧在确认原卷就位且指向正确的套印任务后，才向本服务 multipart 提交痕迹 PDF。套印失败或卡纸后，同样依赖人工取纸并按约定重放。无人自动回送、纸盒编号与机型差异待选型后实测。

套印位置方面，设备与驱动若支持固定偏移与缩放校正，可在实机标定后写入作业参数。随机歪斜、ADF 走纸误差与逐张微变无法由软件消除，业务阈值与验收样机待单独约定。样机验收前不承诺套印精度。

## 2. 形态与架构

老师通过 HTTPS 教育站调用与本机控制台共用的纯 TypeScript SDK，向本机环回地址发起经配对授权的请求。管理员用浏览器打开与 API 同源的 SolidJS 控制台（由 ASP.NET Core 离线托管构建产物），做设备发现、试扫试打与安全配置。教育站与本地服务不同源，须经 §5 配对后方有权访问。首版不提供系统托盘，依赖用户登录后自启进程。控制台页面关闭后，已持久化的扫描与打印任务仍由后台进程执行至结束或取消。

单一 ASP.NET Core 进程托管 API 与控制台下静态资源。默认只绑定回环接口，不对外网口监听。进程运行在 Windows 用户会话内，避免 Session 0 导致 TWAIN 与驱动无法回调。macOS 仅用于日常开发与 Mock 联调，不作为首版交付或验收平台。

SQLite 保存任务、幂等键与状态。扫描作业由 `POST` 提交 JSON 参数，设备逐页出图后写入本机目录，再通过 `GET` 提供页清单与二进制下载。打印作业仅接受 multipart（`metadata` + `pdf`），输入 PDF 落盘后异步出纸。创建作业时服务端先校验并落库，再异步驱动设备，响应中立即返回 jobId。命令与快照走 HTTP，逐页完成等事件走 WebSocket，客户端以 HTTP 查询为准补全状态。

| 通道 | 用途 |
| --- | --- |
| HTTP | 发现、能力、创建扫描作业（JSON）、创建打印作业（multipart）、轮询、取消、下载扫描页 |
| WebSocket | jobId、revision、pageId 等通知，供 SDK 增量刷新 |
| 本机文件 | 扫描页与打印输入 PDF 暂存，绑定任务 |

## 3. 适配器与平台策略

扫描与打印经适配器层统一作业模型，主推 NAPS2.Sdk 处理扫描图像管线，SkiaSharp 负责扫描页编码与必要的图像处理。网络复合机优先 eSCL 与 IPP Everywhere 发现与能力协商。网页经 HTTPS 向本机 Agent 提交打印任务时仅在这一跳使用 multipart 上传 PDF 与 `metadata`，落盘后由打印适配器按设备能力下发，不因 multipart 而再向打印机做二次 HTTP 上传。

网络 eSCL 与 IPP 可用时优先走路径；在本机不可达时，Windows 10 x64 备选为 TWAIN（必要时 WIA）扫描与 Windows 原生打印栈或厂商驱动打印。Windows 11、Windows 10 32 位、ARM64、macOS 与 Linux 不在首版产品范围内。

支持 IPP Everywhere 的打印机须查询 `document-format-supported` 是否包含 `application/pdf`。打印适配器在核验通过后以 IPP 向设备发送已落盘的 PDF 字节流，并在目标机型上用业务样张实测完整出纸。若不支持直接接收 PDF，则走已验证的系统打印适配器或明确拒绝任务，不把扫描页编码或图像流转当作打印入参。请求超出现有能力的参数时返回错误，禁止静默降级。关注进程位数、纸盒与物理尺寸、缩放与偏移、大 PDF 内存。Mock 适配器用于无实机联调。

零商业扫描 SDK 预算。NAPS2.Sdk 及传递依赖采用 LGPL-2.1-or-later 等许可证时，发行包须保留用户替换该库的能力，并履行相应的源码或可链接目标提供义务，具体公示方式在发布前法务或合规核对中定稿。

| 资料 | URL |
| --- | --- |
| NAPS2.Sdk API | https://www.naps2.com/sdk/doc/api/ |
| NAPS2.Sdk 1.6.1 许可证 | https://www.nuget.org/packages/NAPS2.Sdk/1.6.1/License |
| IPP Everywhere | https://www.pwg.org/ipp/everywhere.html |

Windows 10 x64 为产品首版兼容目标，与微软操作系统生命周期及 .NET 官方支持表须分开看待。Windows 10 22H2 常规支持于 2025-10-14 结束；现行 .NET 10 支持操作系统清单未列出普通版 Windows 10 22H2，所列条目侧重特定 Windows 10 企业版与 IoT 企业版等变体。扩展安全更新（ESU）延长系统安全修补，不自动等同于 .NET 10 在该 SKU 上获得官方运行时支持。发行前须对照下表核对目标学校镜像是否在可支持组合内，必要时单独做安装与冒烟验证。

| 资料 | URL |
| --- | --- |
| .NET 10 支持的操作系统 | https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md |
| Windows 10 发行信息 | https://learn.microsoft.com/en-us/windows/release-health/release-information |

本节为设计阶段结论，尚未在目标复合机与 Windows 10 真机上完成端到端验证，实测冲突时以能力表与适配器实现为准回写。

## 4. 接口与事件

基路径 `/api/v1`。HTTP 负责命令、查询与二进制，WS 仅通知。状态以 `GET /{kind}/jobs/{jobId}` 为准，`kind` 为 `scan` 或 `print`。

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/health` | 存活探测 |
| GET | `/version` | 版本标识 |
| GET | `/auth/origins` | 仅控制台，返回 `{origin,scan,print}[]` |
| POST | `/auth/origins` | 仅控制台，`{origin,scan,print,confirm:true}` 覆盖授权，返回 `{code,expiresAt}` |
| POST | `/auth/revoke` | 仅控制台，`{origin,confirm:true}` 撤销，返回 `{ok:true}` |
| POST | `/auth/pair` | 仅预授权 HTTPS 业务源，`{code}` 换 `{accessToken,expiresAt,origin,scan,print}` |
| POST | `/auth/ws-ticket` | 已授权 HTTP 会话换取一次性 WS 票据 `{ticket}` |
| GET | `/devices` | 当前设备列表 |
| POST | `/devices/discover` | 刷新发现 |
| GET | `/devices/{deviceId}/capabilities` | 扫描与打印能力 |
| GET | `/devices/{deviceId}/status` | 设备摘要状态 |
| POST | `/{kind}/jobs` | 创建任务，头 `Idempotency-Key`，`202` 返回 `jobId`；`scan` 为 JSON，`print` 为 multipart（`metadata`+`pdf`） |
| GET | `/{kind}/jobs` | 任务列表 |
| GET | `/{kind}/jobs/{jobId}` | 任务快照含 `revision` |
| DELETE | `/{kind}/jobs/{jobId}` | 请求取消 |
| GET | `/scan/jobs/{jobId}/pages` | 页清单 |
| GET | `/scan/jobs/{jobId}/pages/{pageId}` | 页图像二进制 |

参数仅使用 `capabilities` 已声明项，冲突返回 `device.capabilityMismatch`。扫描示例含 `dpi`、`colorMode`、`paperSource`、`pageSize`、`format`。打印套印示例含 `paperTray`、`mediaSize`（毫米）、`scaling:none`、`offsetMm`、`copies`、`duplex`、`color`。

扫描创建 JSON

```json
{
  "deviceId": "dev-01",
  "options": {
    "dpi": 300,
    "colorMode": "grayscale",
    "paperSource": "feeder",
    "pageSize": {
      "name": "A4"
    },
    "format": "jpeg",
    "jpegQuality": 85
  }
}
```

打印 `metadata` JSON

```json
{
  "deviceId": "dev-02",
  "options": {
    "paperTray": "byPassTray",
    "mediaSize": {
      "widthMm": 210,
      "heightMm": 297
    },
    "scaling": "none",
    "offsetMm": {
      "x": -1.5,
      "y": 0.8
    },
    "copies": 1,
    "duplex": false,
    "color": true
  }
}
```

`202` 接受

```json
{
  "jobId": "scan-7f3c2a1b-4d5e-6789-a012-3456789abcde",
  "status": "accepted",
  "revision": 1
}
```

幂等同键同体复用同一 `jobId` 仍 `202`。同键异体 `409` 且 `error.code=idempotency.conflict`，客户端须停止并用原键原参数向服务端核对是否已创建作业，人工确认前不得自动更换幂等键，服务不自动换键。

WS `/api/v1/events`。已授权 HTTP 先调 `POST /auth/ws-ticket` 换一次性 WS 票据，连接后首帧提交票据，鉴权前禁止订阅业务事件，超时未鉴权关闭连接，禁止把 Bearer 或票据放入 URL。

页完成事件

```json
{
  "type": "scan.pageCompleted",
  "jobId": "scan-7f3c2a1b-4d5e-6789-a012-3456789abcde",
  "revision": 13,
  "pageId": "page-0003",
  "sequence": 3,
  "occurredAt": "2026-03-22T08:00:15.000Z"
}
```

另有 `scan.jobStatusChanged`、`print.jobStatusChanged`、`device.statusChanged`。客户端用 `pageId` 去重、用 `sequence` 排序补拉。连接保活采用 `ping`/`pong`，不含业务数据。错误统一 `error.code` 与 HTTP 状态，如 `auth.missing`、`auth.forbidden`、`device.busy`、`storage.quotaExceeded`。

## 5. 本机安全与数据保护

用户登录态下运行的 C# 服务。控制台页面与 REST、WS 同源（同一 Host 与端口），教育站为跨源调用方。默认只监听回环，端口示例 `19876`。生产跨站访问须 TLS（`https`/`wss`）且证书信任与浏览器本地网络权限均在目标环境实测，结论待定后再固化部署。

除本机环回访问控制台静态资源外，所有跨源 HTTP 与 WS 须校验请求 `Origin` 与 `Host`（WS 握手含 `Origin`），仅已配对且权限范围内的源可读设备、创建任务、拉取扫描页。信任源为精确 Origin（协议、主机、端口）。配对前管理员可在本机控制台主动添加业务源及扫描、打印权限。已列入预授权名单的 HTTPS 教育源可通过一次性配对码完成首次绑定并换取短期 Bearer。配对流程在本机生成一次性码，用户在受信上下文输入后绑定该源。CORS 白名单仅已授权源，`OPTIONS` 预检不要求 Bearer。控制台内的撤销、改权、加源等管理操作须本机身份验证（如系统登录或本机二次确认），不接受任意网页跨站表单提交。

浏览器 HTTP 带 `Authorization: Bearer`。WS 连接凭首帧提交的一次性票据，票据校验通过即作废，每条连接单独换票。配对撤销、Bearer 过期或主动吊销会话时，对应已建立的 WS 才断开，不因换票规则误杀其他合法连接。作业目录、临时 PDF、扫描页与事件推送按授权主体隔离，扫描页视为敏感数据。日志不落页图、PDF 字节、令牌与幂等键全文。临时文件在终态后按策略删除，磁盘总占用与单作业上限由配置给出，过期时间明确，触顶返回 `storage.quotaExceeded`。

### 5.1 当前 Mock 的实现边界

管理接口要求本机控制台头 `X-OTP-Console: 1`。控制台在展示目标来源、权限和操作后果后请求二次确认。服务校验 `confirm:true`，没有独立的 OS 管理员认证。加源、重新签发、改权和撤销都会清除目标来源的旧码并使其会话失效。请求体使用 JSON，`expiresAt` 为 ISO 8601 UTC。业务站点从浏览器直接配对，此后包括健康检查与换票在内的跨站 HTTP 均用 `Authorization: Bearer <accessToken>`。WS 鉴权失效关闭码为 `4401`。

隔离单位为精确 Origin，控制台单独隔离。站内账号、路径和浏览器标签页不构成独立主体。改权、撤销不删除历史任务或已下载数据。授权表持久化，码和会话只在内存中。浏览器来源检查和 CORS 无法防御本机恶意进程、受信页面 XSS 或本机数据目录泄露。生产 TLS 部署、磁盘配额和保留期须另行验收。详见[业务站点接入与故障处理](business-integration.md)。

## 6. 任务与异常恢复

本机任务状态落在 SQLite 与配套目录中，扫描页二进制与打印输入 PDF 按 jobId 分目录存放。新任务先完整落盘并写入记录，再进入设备互斥队列，避免崩溃时“已调度但未记账”。扫描每页先写入页文件并更新清单，再发出 scan.pageCompleted 类通知，保证断线后 HTTP 能拉到已产出的页。

同一物理设备同一时刻只跑一个活动作业，由服务层串行调度。任务状态机覆盖已创建、已提交、执行中、已暂停、可恢复、已完成、已取消、失败与结果未知，迁移在同一事务中提交，查询读到的是已提交快照。

幂等以调用方标识、操作类型与 Idempotency-Key 为维度做原子判重。请求体参与摘要以规范化后的扫描/打印参数与 PDF 原始字节为准，不把 multipart 分块边界计入摘要。相同三元组且摘要一致则返回同一 jobId 与当时快照，摘要冲突则拒绝。幂等记录保存期须覆盖 SDK 重试窗口，窗口内允许同键原参查询与复用。超过窗口后服务不代为自动重试出纸或重扫，由用户核对出纸与纸路情况后再决策。客户端可见的受理成功只表示服务已持久化并接受调度，不等于设备已接收作业，更不等于纸已出。打印引擎或纸路结果未知时，禁止仅凭同键自动再次出纸。

HTTP 响应丢失时，客户端应以相同 Idempotency-Key 与相同请求体重试或查询，由本机服务返回已有 jobId，不由浏览器臆测是否成功。设备侧活动作业号、纸路是否已消费由本机服务在续作前查询与对照，浏览器不直接判定。无法与设备状态对齐时标记未知并等待人工，不盲重印或盲重扫。取消请求受理后进入取消待确认态，纸路不可即时中断时保持取消待确认直至终态；仅靠客户端超时不得假定取消已成功。

进程崩溃或强杀重启后，对执行中或结果未知的作业不自动重扫、不重印，保留已落盘页与输入文件，由控制台或教育业务决定续作或作废。服务不承担 OCR、批阅、学生与原卷的匹配及出纸顺序编排。

断线后以 HTTP 作业快照与页清单为准补拉，按 pageId 与 revision 去重。卡纸、取纸、开盖等将作业置为可恢复或失败，并记录最后可靠页序号。同纸续扫是否允许只看适配器能力，服务不静默降级。终态作业超保留策略后才清理文件与记录。

## 7. 连接与休眠

服务存活、WebSocket 连接、设备在线/忙碌/错误分三层维护。浏览器断线、设备离线、本机服务未启动是三种不同情形，客户端分别提示，不把 WS 断开等同为扫描仪故障。

仅熄屏通常对本机服务与环回连接影响很小，作业可继续。系统睡眠会挂起进程与网络，唤醒后不可仅凭 WebSocket 仍为 OPEN 判断可用，应先主动 HTTP 探测（如 `GET /health` 与关键作业快照）。HTTP 探测成功后，若仍复用原 WS 连接，须再验证应用层 `pong` 响应，避免长期假在线；必要时重建 WSS 并刷新设备状态。浏览器后台标签可能被节流或冻结定时器，表现为心跳迟滞的假在线，前台恢复时合并为一次探测与重连，多个可见/获焦/时间跳变事件不重复触发重连风暴。

主命令与查询走 HTTPS，事件走 WSS。纯 TS SDK 建议默认应用层心跳间隔 10 秒、单次读写超时 5 秒，上述时限只作用于心跳与空闲读写的探测，不限制 multipart 文件上传与页下载等大载荷请求。连续心跳失败 2 次后进入退避重连，退避上限约 30 秒并加抖动，以上为建议值非硬需求。同一 jobId 的补页、重订阅与对账应合并同一任务的并发恢复请求，避免并行重复拉取。未授权或凭据失效时停止自动重试，经本机配对恢复后再连。

WSS 断开后可低频轮询作业与页清单，恢复 WSS 后关闭多余轮询。重连顺序为先建立 WS 并订阅，暂存其间到达的事件，再拉 HTTP 快照，按 revision 补全并合并，页级按 pageId 去重。另以较低频率对账作业 revision 与本地已收页，防止最后一则通知丢失后长期缺页。

设备从睡眠恢复后，在新作业前建议轻量刷新 discover 与 capabilities，差异仅展示，不改写进行中任务参数。

## 8. 实施与验收

**阶段划分**

| 阶段 | 范围 |
| --- | --- |
| P0 | 首版仅在 Windows 10 x64 上完成交付验收。Mock 可用于开发联调，不可替代该平台的真机贯通。真机场景含清洁安装 Agent、用户登录自启、浏览器跨站配对、ADF 逐页扫描、静默 PDF 套印、休眠唤醒后的连接恢复及未知态下不重复出纸。须记录系统构建号、浏览器版本、打印扫描驱动与复合机型号。不得仅用 Windows 11、其他 CPU 架构或仅用 Mock 代替 Win10 x64 签收。任一项失败则阻断该版本发布并回修适配与部署方案。另含入库、页通知、取消与未知态、服务重启后 SQLite 可查历史 job。 |
| P1 | 托盘、多设备切换、日志导出与容量告警 |

**验收矩阵（场景与可观测结果）**

| 场景 | 可观测结果 |
| --- | --- |
| HTTPS 教育站首次配对与撤销 | 一次性码绑定后 API/WS 可用，撤销后跨源请求被拒且 SDK 停止重试 |
| 关闭控制台页面后发起扫描 | 教育站或 SDK 仍可提交扫描作业，页落盘且通知与 GET 一致 |
| 扫描 50 页，在第 20 页起仅断 WS（链路不断网） | 重连后清单与本地合并为 50 个唯一 pageId，无缺页重复，revision 可核对 |
| WS 断开且本机服务进程不可用 | 恢复后凭 HTTP 快照与对账补齐状态，不凭空新建并行作业 |
| 打印提交后 HTTP 响应丢失，客户端重复 POST | 同键同体得同一 jobId 且无第二路打印，同键不同体被拒绝 |
| 作业执行中请求取消 | 可取消阶段中止，纸路不可中断时进入取消待确认直至终态 |
| 未授权调用 API 或 WS | 拒绝访问，SDK 停止自动重试 |
| 卡纸或中途取纸 | 作业可恢复或失败，已扫页可下载，控制台有下一步指引 |
| 整机合盖睡眠再唤醒 | 唤醒后先 HTTP 探测再重连，结果未知的打印不自动重印 |
| 提交瞬间服务崩溃 | 重启后查库与设备，作业为未知或已受理，不盲重印 |
| 原卷编号样张套印 | 按约定纸向与进纸顺序，四角套准偏差可测量并记入日志，合格阈值由业务后续给定 |

**关键待决项**

实机纸路是单通道回印还是人工二次进纸，需样张走纸后写入适配器能力。心跳、退避、轮询间隔与未知作业保留时长由联调后填入，本设计不写成硬指标。各学校浏览器对 Agent 本机环回或代理的证书信任、以及本地网络权限提示的实际表现，须在代表性校园网与终端上实测并写入部署说明。目标复合机型号清单与套准合格阈值（毫米级）待业务与样机验收共同确定。
