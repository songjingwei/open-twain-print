import type { Device, DeviceTelemetry, Job } from "@open-twain-print/sdk";
import { paperTrayLabel, protocolLabel } from "./labels";

export type DeviceStatusMode = "scan" | "print" | "jobs" | null;

const REASON_BASE: Record<string, string> = {
  "media-jam": "卡纸",
  "media-empty": "缺纸",
  "media-low": "纸量偏低",
  "door-open": "舱门打开",
  "cover-open": "盖板打开",
  "toner-low": "碳粉偏低",
  "toner-empty": "碳粉用尽",
  "marker-supply-low": "耗材偏低",
  "marker-supply-empty": "耗材用尽",
  "offline": "离线",
  "paused": "已暂停",
  "input-tray-missing": "纸盒未装入",
  "adf-jam": "ADF 卡纸",
  "adf-misfed": "ADF 进纸失败",
};

const SEVERITY: Record<string, string> = {
  report: "报告",
  warning: "警告",
  error: "错误",
};

export function splitReason(reason: string): { base: string; severity: string | null } {
  const match = /^(.*)-(report|warning|error)$/i.exec(reason.trim());
  if (match) return { base: match[1]!, severity: match[2]!.toLowerCase() };
  return { base: reason.trim(), severity: null };
}

const ADF_STATES: Record<string, string> = {
  "scanner-adf-empty": "ADF 无纸",
  "adf-empty": "ADF 无纸",
  scanneradfempty: "ADF 无纸",
  "adf-loaded": "ADF 有纸",
  scanneradfloaded: "ADF 有纸",
  "adf-processing": "ADF 进纸中",
};

export function reasonLabel(reason: string): string {
  const { base, severity } = splitReason(reason);
  const key = base.toLowerCase();
  const mapped = adfState(reason) ?? (Object.hasOwn(REASON_BASE, key) ? REASON_BASE[key] : protocolLabel(base));
  const tag = severity ? SEVERITY[severity] : null;
  return tag ? `${mapped}（${tag}）` : mapped;
}

function adfState(reason: string): string | undefined {
  const key = splitReason(reason).base.toLowerCase();
  return Object.hasOwn(ADF_STATES, key) ? ADF_STATES[key] : undefined;
}

function isFaultReason(reason: string): boolean {
  const { base, severity } = splitReason(reason);
  if (base.toLowerCase() === "loaded") return false;
  return severity === "error" || isBlockingReason(reason);
}

/** Report/warning (e.g. media-empty-report) is informational; one empty tray must not block other paths. */
export function isBlockingReason(reason: string): boolean {
  const { base, severity } = splitReason(reason);
  if (severity === "report" || severity === "warning") return false;
  const key = base.toLowerCase();
  return key === "media-jam" || key === "door-open" || key === "cover-open" ||
    key === "toner-empty" || key === "offline" || key === "paused" || key === "adf-jam" || key === "adf-misfed";
}

function trayTitle(tray: { id: string; name: string }): string {
  const named = tray.name?.trim();
  if (named) {
    const labeled = paperTrayLabel(named);
    if (labeled !== named) return labeled;
    return named;
  }
  return paperTrayLabel(tray.id);
}

function paperState(hasPaper: boolean | null | undefined): string {
  if (hasPaper === true) return "有纸";
  if (hasPaper === false) return "无纸";
  return "未知";
}

function formatQty(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1).replace(/\.0$/, "");
}

/** Ignore negative counts and bypass trays that report level &gt; capacity. */
export function trayRemain(tray: { level?: number | null; capacity?: number | null }): string | null {
  const level = tray.level;
  const capacity = tray.capacity;
  const hasLevel = level != null && Number.isFinite(level) && level >= 0;
  const hasCapacity = capacity != null && Number.isFinite(capacity) && capacity > 0;
  if (hasLevel && hasCapacity) {
    if (level > capacity) return null;
    return `余 ${formatQty(level)}/${formatQty(capacity)}`;
  }
  if (hasLevel) return `余量 ${formatQty(level)}`;
  return null;
}

function showFeeder(device: Device, mode?: DeviceStatusMode): boolean {
  if (device.canScan === false) return false;
  if (mode === "print") return device.canScan === true;
  return mode === "scan" || device.canScan === true;
}

export function feederLine(device: Device | null | undefined, mode?: DeviceStatusMode): string | null {
  if (!device || !showFeeder(device, mode)) return null;
  const telemetry: DeviceTelemetry | null | undefined = device.telemetry;
  if (!telemetry) return null;
  const reported = telemetry.reasons.map(adfState);
  if (reported.includes("ADF 进纸中")) return "ADF 进纸中";
  if (telemetry.feederHasPaper === true) return "ADF 有纸";
  if (telemetry.feederHasPaper === false) return "ADF 无纸";
  const first = reported.find(Boolean);
  if (first) return first;
  if (telemetry.feederHasPaper === null && mode !== "print") return "ADF 纸张未知";
  return null;
}

export function trayLine(tray: { id: string; name: string; hasPaper: boolean | null; level?: number | null; capacity?: number | null }): string {
  const remain = trayRemain(tray);
  return remain ? `${trayTitle(tray)}：${paperState(tray.hasPaper)}，${remain}` : `${trayTitle(tray)}：${paperState(tray.hasPaper)}`;
}

const TONER_COLORS: Record<string, string> = {
  black: "黑色", cyan: "青色", magenta: "品红色", yellow: "黄色",
};

export function supplyLine(supply: { name: string; percent: number | null }): string {
  const color = /\b(black|cyan|magenta|yellow)\b/i.exec(supply.name)?.[0].toLowerCase();
  const name = color ? `${TONER_COLORS[color]}碳粉（${supply.name}）` : supply.name;
  const percent = supply.percent;
  if (percent == null || !Number.isFinite(percent) || percent < 0 || percent > 100) return `${name}：未知`;
  return `${name}：${Math.round(percent)}%`;
}

export function deviceStatusLabel(device: Device): string {
  const status = protocolLabel(device.status);
  return device.telemetry?.live === false ? `非实时 · ${status}` : status;
}

export function deviceStatusSummary(device: Device | null | undefined, mode?: DeviceStatusMode): string {
  if (!device) return "";
  const tel = device.telemetry;
  const parts: string[] = [deviceStatusLabel(device)];
  if (tel?.acceptingJobs === false) parts.push("暂不接件");
  if (!tel) return parts.join(" · ");

  const blocking = tel.reasons.filter(isBlockingReason).map(reasonLabel);
  parts.push(...blocking);

  const trays = tel.trays ?? [];
  const empty = trays.filter((t) => t.hasPaper === false).length;
  const withPaper = trays.filter((t) => t.hasPaper === true).length;
  const unknown = trays.filter((t) => t.hasPaper == null).length;
  if (empty && withPaper) parts.push(`${empty} 个纸盒无纸`);
  else if (empty && !withPaper && trays.length) parts.push(empty === trays.length ? "纸盒无纸" : `${empty} 个纸盒无纸`);
  else if (!empty && unknown && !withPaper && trays.length) parts.push("纸盒余量未知");

  const feeder = feederLine(device, mode);
  if (feeder) parts.push(feeder);
  const depth = tel.queueDepth ?? tel.localQueueDepth;
  if (depth != null && depth > 0) parts.push(`排队 ${depth}`);

  const extra = unique(tel.reasons.filter((reason) => {
    if (isBlockingReason(reason) || adfState(reason)) return false;
    return empty === 0 || splitReason(reason).base.toLowerCase() !== "media-empty";
  }).map(reasonLabel)).filter((label) => !parts.includes(label));
  if (extra.length === 1) parts.push(extra[0]!);
  else if (extra.length > 1) parts.push(`${extra.length} 项提示`);

  return unique(parts).join(" · ");
}

export function deviceStatusDetails(device: Device | null | undefined, mode?: DeviceStatusMode): string[] {
  if (!device?.telemetry) return [];
  const tel = device.telemetry;
  const lines: string[] = [];
  const reasons = tel.reasons.filter((r) => !adfState(r));
  const faults = reasons.filter(isFaultReason);
  const notices = reasons.filter((r) => !isFaultReason(r));
  if (faults.length) lines.push(`异常：${faults.map(reasonLabel).join("、")}`);
  if (notices.length) lines.push(`提示：${notices.map(reasonLabel).join("、")}`);
  const feeder = feederLine(device, mode);
  if (feeder) lines.push(feeder);
  for (const tray of tel.trays ?? []) lines.push(trayLine(tray));
  for (const supply of tel.supplies ?? []) lines.push(supplyLine(supply));
  if (tel.localQueueDepth != null) lines.push(`本机排队 ${tel.localQueueDepth} 项`);
  if (tel.queueDepth != null) {
    const source = tel.source?.toLowerCase();
    const label = tel.localQueueDepth != null || source === "ipp" ? "设备排队"
      : source === "windows-spooler" || source === "cups" ? "本机排队" : "排队";
    lines.push(`${label} ${tel.queueDepth} 项`);
  }
  if (tel.acceptingJobs === false) lines.push("当前不接受新作业");
  else if (tel.acceptingJobs === true) lines.push("正在接受作业");
  const source = sourceLabel(tel.source);
  lines.push(tel.live ? `实时 · ${source}` : `缓存 · ${source}`);
  return lines;
}

function sourceLabel(source: string | undefined): string {
  const value = source?.trim();
  if (!value) return "设备";
  return value.split("+").map((part) => {
    switch (part.trim().toLowerCase()) {
      case "windows-spooler": return "Windows 打印队列";
      case "cups": return "CUPS 打印队列";
      case "ipp": return "IPP 设备";
      case "catalog": return "设备列表";
      default: return protocolLabel(part.trim());
    }
  }).join(" 与 ");
}

export function jobProgressLine(job: Pick<Job, "kind" | "status" | "pageCount" | "progress" | "errorCode">): string {
  const progress = job.progress;
  if (!progress) {
    return job.pageCount > 0 ? `已处理 ${job.pageCount} 页` : "";
  }
  const { stage, current, total } = progress;
  const knownTotal = total != null && total > 0;
  const count = knownTotal ? `${current}/${total}` : String(current);
  switch (stage) {
    case "scanning":
      return knownTotal ? `已扫描 ${count} 面` : `已扫描 ${current} 面`;
    case "rendering":
      return knownTotal ? `已渲染 ${count} 页` : `已渲染 ${current} 页`;
    case "spooling":
      return knownTotal ? `已送队列 ${count} 页` : `已送队列 ${current} 页`;
    case "submitting":
      return "正在提交（页数未知）";
    case "submitted":
      return "已提交到系统或设备（不等于出纸）";
    default:
      return knownTotal ? `${stage} ${count}` : `${stage} ${current}`;
  }
}

function unique(items: string[]): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const item of items) {
    if (!item || seen.has(item)) continue;
    seen.add(item);
    out.push(item);
  }
  return out;
}
