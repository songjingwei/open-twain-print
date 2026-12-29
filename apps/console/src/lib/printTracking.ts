import type { Job, PrintTracking, PrintTrackingSource, PrintTrackingState } from "@open-twain-print/sdk";
import { isActiveStatus } from "./jobs";
import { reasonLabel } from "./deviceStatus";

export const PRINT_TRACKING_POLL_MS = 2500;
export const PRINT_TRACKING_SOFT_LIMIT = 4;

const SOURCE_LABEL: Record<string, string> = {
  windows: "Windows 打印队列",
  ipp: "IPP 设备",
  cups: "CUPS 打印队列",
  mock: "模拟",
  none: "无设备作业",
};

export function printTrackingSourceLabel(source: PrintTrackingSource | string | undefined): string {
  const value = source?.trim();
  if (!value) return "未知来源";
  return value.split("+").map((part) => {
    const key = part.trim().toLowerCase();
    return SOURCE_LABEL[key] ?? part.trim();
  }).join(" 与 ");
}

function completedLabel(source: string | undefined): string {
  const key = source?.split("+")[0]?.trim().toLowerCase();
  if (key === "windows" || key === "cups") return "队列报告完成";
  if (key === "ipp" || key === "mock") return "设备报告完成";
  return "报告完成";
}

export function printTrackingStateLabel(
  state: PrintTrackingState | string | undefined,
  source?: PrintTrackingSource | string,
): string {
  switch (state) {
    case "pending": return "等待处理";
    case "processing": return "作业处理中";
    case "stopped": return "已停止";
    case "completed": return completedLabel(source);
    case "cancelled": return "已取消";
    case "aborted": return "已中止";
    case "unknown": return "未知";
    case "unavailable": return "无法查询设备作业";
    default: return state || "未知";
  }
}

export function isPrintTrackingDeviceTerminal(state: string | undefined): boolean {
  return state === "completed" || state === "cancelled" || state === "aborted";
}

export function shouldStopPrintTrackingPoll(
  tracking: PrintTracking | null | undefined,
  job: Pick<Job, "status"> | null | undefined,
  options?: { unsupported?: boolean; softFailures?: number; collapsed?: boolean },
): boolean {
  if (options?.collapsed) return true;
  if (options?.unsupported) return true;
  const active = !job || isActiveStatus(job.status);
  if ((options?.softFailures ?? 0) >= PRINT_TRACKING_SOFT_LIMIT && !active) return true;
  if (!tracking) return false;
  if (isPrintTrackingDeviceTerminal(tracking.state)) return true;
  if (tracking.state === "unavailable") return !active;
  return false;
}

function countLine(kind: "面" | "张", completed: number | null | undefined, total: number | null | undefined): string | null {
  if (completed == null && total == null) return null;
  if (completed == null) return `${kind}已处理数未知`;
  if (total == null || total <= 0) return `已处理 ${completed} ${kind}（总数未知）`;
  return `已处理 ${completed}/${total} ${kind}`;
}

export function isPrintTrackingFault(tracking: PrintTracking | null | undefined): boolean {
  if (!tracking) return false;
  if (tracking.state === "stopped" || tracking.state === "aborted" || tracking.state === "unknown") return true;
  return tracking.reasons.some((reason) => {
    const lower = reason.toLowerCase();
    return lower.includes("jam") || lower.includes("media-empty") || lower.includes("offline") || lower.includes("error");
  });
}

export function printJobStatusLabel(
  status: Job["status"],
  tracking: PrintTracking | null | undefined,
): string {
  if (tracking && status === "completed") return "已提交";
  const map: Record<Job["status"], string> = {
    accepted: "已受理",
    running: "执行中",
    paused: "已暂停",
    completed: "已完成",
    cancelled: "已取消",
    failed: "失败",
    unknown: "未知",
  };
  return map[status] ?? status;
}

export function printTrackingSummary(tracking: PrintTracking | null | undefined): string {
  if (!tracking) return "";
  const live = tracking.live ? "实时" : "非实时";
  return `${printTrackingStateLabel(tracking.state, tracking.source)} · ${live} · ${printTrackingSourceLabel(tracking.source)}`;
}

export function printTrackingDetails(tracking: PrintTracking | null | undefined): string[] {
  if (!tracking) return [];
  const lines: string[] = [];
  if (tracking.externalJobId?.trim()) lines.push(`设备作业标识：${tracking.externalJobId.trim()}`);
  const reasons = tracking.reasons.map(reasonLabel).filter(Boolean);
  if (reasons.length) lines.push(`原因：${reasons.join("、")}`);
  const impressions = countLine("面", tracking.impressionsCompleted, tracking.impressionsTotal);
  const sheets = countLine("张", tracking.sheetsCompleted, tracking.sheetsTotal);
  if (impressions) lines.push(impressions);
  if (sheets) lines.push(sheets);
  if (!impressions && !sheets) lines.push("处理计数未知（已提交或队列消失不等于出纸）");
  if (isPrintTrackingFault(tracking) || tracking.state === "processing" || tracking.state === "completed") {
    lines.push("请核对纸张，勿自动重印");
  }
  return lines;
}

export function isNewerPrintTracking(next: PrintTracking, prev: PrintTracking | null | undefined): boolean {
  if (!prev) return true;
  if (next.jobId !== prev.jobId) return next.jobId.length > 0;
  const nextAt = Date.parse(next.observedAt);
  const prevAt = Date.parse(prev.observedAt);
  if (Number.isNaN(nextAt) || Number.isNaN(prevAt)) return true;
  return nextAt >= prevAt;
}
