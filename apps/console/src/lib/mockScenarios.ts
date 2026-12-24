import { OtpError, type Capabilities as SdkCapabilities, type PrintOptions, type ScanOptions } from "@open-twain-print/sdk";
import { apiErrorLabel } from "./errors";

export type MockScanScenario = "normal" | "jam" | "offline" | "busy";
export type MockPrintScenario = "normal" | "busy" | "offline" | "outOfPaper" | "unknown";

export interface ConsoleScanOptions extends ScanOptions {
  mockPages?: number;
  mockScenario?: MockScanScenario;
  mockFaultPage?: number;
}

export interface ConsolePrintOptions extends PrintOptions {
  mockScenario?: MockPrintScenario;
}

export interface RawCapabilities extends SdkCapabilities {
  mockScanScenarios?: string[];
  mockPrintScenarios?: string[];
}

export async function fetchMockMarksPdf(pages: number): Promise<Blob> {
  const response = await fetch(`/api/v1/mock/marks.pdf?pages=${encodeURIComponent(pages)}`, {
    credentials: "omit",
    cache: "no-store",
  });
  if (!response.ok) throw await OtpError.fromResponse(response);
  return response.blob();
}

const SCAN_SCENARIO_ZH: Record<string, string> = {
  normal: "正常",
  jam: "卡纸",
  offline: "离线",
  busy: "设备忙",
};

const PRINT_SCENARIO_ZH: Record<string, string> = {
  normal: "正常",
  busy: "设备忙",
  offline: "离线",
  outOfPaper: "缺纸",
  unknown: "结果未知",
};

export function mockScanScenarioLabel(value: string): string {
  return SCAN_SCENARIO_ZH[value] ?? value;
}

export function mockPrintScenarioLabel(value: string): string {
  return PRINT_SCENARIO_ZH[value] ?? value;
}

/** Only when capabilities declare mock*Scenarios (non-empty). */
export function declaredMockScenarios(
  fromApi: string[] | undefined,
): string[] | null {
  if (!fromApi?.length) return null;
  return [...fromApi];
}

export function mockScanScenarioHint(value: MockScanScenario | ""): string | null {
  switch (value) {
    case "jam":
    case "offline":
      return "在下方故障页开始前失败，此前已成功页仍保留在预览中。";
    case "busy":
      return "提交时将直接返回「设备忙」（409），不会创建新任务。";
    default:
      return null;
  }
}

export function mockPrintScenarioHint(value: MockPrintScenario | ""): string | null {
  switch (value) {
    case "outOfPaper":
      return "任务将暂停，补纸后可继续同一打印任务，或取消。";
    case "unknown":
      return "任务结果为未知状态；请勿重复提交相同文件。";
    case "busy":
      return "提交时将直接返回「设备忙」（409），不会创建新任务。";
    case "offline":
      return "打印将失败并报告离线。";
    default:
      return null;
  }
}

export function shouldShowMockFaultPage(
  scenario: MockScanScenario | "",
): scenario is "jam" | "offline" {
  return scenario === "jam" || scenario === "offline";
}

export function clampMockFaultPage(raw: number, mockPages: number): number {
  const pages = Math.min(50, Math.max(1, Math.floor(mockPages) || 1));
  if (!Number.isFinite(raw)) return 1;
  const n = Math.floor(raw);
  return Math.min(pages, Math.max(1, n));
}

export function jobErrorLabel(code: string | null | undefined): string | null {
  if (!code) return null;
  const map: Record<string, string> = {
    "device.paperJam": "卡纸",
    "device.offline": "设备离线",
    "device.outOfPaper": "缺纸",
    "device.busy": "设备忙",
    "print.invalidPdf": "请选择可读取的 1–50 页 PDF",
    "print.pageSizeMismatch": "PDF 页面尺寸或方向与所选纸张不符",
    "print.queueUnavailable": "请检查 Windows 打印队列和驱动状态",
    "print.outcomeUnknown": "打印结果未知",
  };
  return (Object.hasOwn(map, code) ? map[code] : undefined) ?? apiErrorLabel(code) ?? code;
}

export function jobStatusDetail(job: {
  status: string;
  errorCode?: string | null;
  kind: string;
}): string | null {
  if (job.kind === "print" && job.status === "unknown") {
    const err = jobErrorLabel(job.errorCode);
    return err ? `${err}。请勿重复提交` : "结果未知，请勿重复提交";
  }

  const err = jobErrorLabel(job.errorCode);
  if (err && (job.status === "paused" || job.status === "failed")) return err;
  if (job.kind === "scan" && job.status === "failed") return "扫描失败，请检查设备后重试";
  return null;
}

