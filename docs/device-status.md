# 设备状态与任务进度

业务端需要分别回答两个问题。设备现在能不能工作？刚提交的那份任务走到了哪一步？同一台复合机可以有多个扫描协议和打印队列，状态可能不同。请按所选 `deviceId` 读取，不要用设备名称合并。

## 查询设备

使用 `GET /api/v1/devices/{deviceId}/status` 查询当前设备。返回值沿用设备列表的基本字段，新增 `telemetry`。列表里的 `status` 来自发现时的快照，展示当前状态请使用状态接口。旧版 Agent 可能没有 `telemetry`。

```ts
const device = await client.deviceStatus(deviceId);
const state = device.telemetry;
if (state?.live) {
  for (const tray of state.trays) {
    const paper = tray.hasPaper == null ? "纸量未知" : tray.hasPaper ? "有纸" : "无纸";
    console.log(tray.name, paper);
  }
}
```

| 字段 | 使用建议 |
| --- | --- |
| `observedAt`、`source`、`live` | 标示快照时间、来源以及是否取得实时信息。系统队列与打印机本体的观测范围不同。实时查询失败时不要继续把旧读数标成当前值。 |
| `reasons` | 同时保留多个原因。常见信号包括 `media-jam`、`media-empty`、`media-low`、`door-open`、`toner-low`。保留未识别的原因以便诊断。 |
| `queueDepth`、`localQueueDepth`、`acceptingJobs` | `queueDepth` 优先取 IPP 设备队列，缺少时使用系统队列。合并来源时 `localQueueDepth` 单列本机队列，两个数量不能相加。`acceptingJobs` 表示设备能否接收新作业。 |
| `feederHasPaper` | 自动进纸器是否有原稿。平板扫描无需 ADF 有纸。 |
| `trays[]` | 每个纸路有 `id`、`name`、`hasPaper`，可选 `level`、`capacity`。实际打印时仍应从 `capabilities.paperTrays` 选择可提交的纸路。 |
| `supplies[]` | 耗材名称和可用的 `percent`。仅在设备提供可信数值时展示百分比。 |

`null` 或缺少字段表示未获知。`false` 表示明确的否定值，`0` 是有效读数。不要把无法获取状态解释成离线、缺纸或无故障。某个纸盒缺纸时，其他纸路仍可能可用。若设备只报告整机缺纸，请勿给每个纸盒都标上“无纸”。

Windows 使用系统打印队列状态，macOS 使用 CUPS。对可定位的 IPP 设备还会查询打印机本体。`media-empty-report` 是提示，`media-jam-error` 是故障。若同一台扫描仪同时提供 WIA 和 eSCL，可选 eSCL 获取设备报告的进纸器状态。TWAIN、WIA 在空闲时可能只有 `catalog` 发现信息，执行中发生的驱动错误仍可从任务 `errorCode` 获取。

C# 使用 `await client.GetDeviceStatusAsync(deviceId, cancellationToken)`。只轮询当前选中的设备。建议上一次请求结束后等待 3–5 秒再查；切换设备时取消旧请求或丢弃迟到的结果。查询设备状态不需要重新发现设备、重新加载纸型或提交试印任务。

## 查询任务

任务列表和详情使用相同的 `progress` 结构。按 `jobId` 和 `revision` 更新快照。WebSocket 的任务变更事件用于触发刷新，漏事件或连接恢复后应通过 HTTP 重新读取。任务终态以 `status` 为准；出错时结合 `errorCode` 和设备状态排查。

| `progress.stage` | 读数含义 |
| --- | --- |
| `scanning` | 成功保存的扫描面数。双面扫描的一张原稿一般产生两面，过滤空白页会改变面数。 |
| `rendering` | 已完成渲染的文档页数。 |
| `spooling` | 已提交给系统队列的文档页数。 |
| `submitting` | 正在提交整份作业。若后端无法报告逐页进度，请显示阶段文字。 |
| `submitted` | 系统队列或设备已接受作业。仍需核对实际出纸。 |

`current` 是本阶段的计数。只有 `total` 已知且大于零，才能计算该阶段的比例。不要用扫描上限 `pageLimit` 当作实际总页数，也不要将份数当作页数。任务尚未开始或旧版记录缺少进度时，可用扫描任务的 `pageCount` 和现有任务状态显示。

卡纸后应先核对 `GET /api/v1/scan/jobs/{jobId}/pages` 和原稿位置，再决定从哪张续扫。`paused` 打印任务清除故障后可按任务能力恢复。遇到 `unknown` 时请先核对队列和实际输出，避免重复套印。设备恢复空闲也不能证明某个任务已成功出纸。
