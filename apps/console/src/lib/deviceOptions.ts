import type { Device, ScanColorMode, ScanOptions, ScanPaperSource, ScannerProtocol } from "@open-twain-print/sdk";
import type { Capabilities } from "../hooks/useConsole";
import { pickOption } from "./selectValue";

const scannerProtocols: readonly ScannerProtocol[] = ["twain", "wia", "escl"];

export function requiresExplicitScannerSelection(device: Device): boolean {
  return device.mock !== true && !device.discoveryOnly && (
    device.mock === false || device.canScan === true ||
    scannerProtocols.some((protocol) => protocol === device.protocol)
  );
}

export function pickPaperTray(trays: string[] | undefined): string {
  if (!trays?.length) return "byPassTray";
  return trays.includes("byPassTray") ? "byPassTray" : trays[0]!;
}

export function pickPaperSource(sources: string[]): string {
  if (!sources.length) return "feeder";
  return sources.includes("feeder") ? "feeder" : sources[0]!;
}

export function pickPageSizeName(pageSizes: string[]): string {
  const a4 = pageSizes.find((s) => typeof s === "string" && s.toUpperCase() === "A4");
  return a4 ?? pageSizes[0] ?? "A4";
}

export function supportsJpegScan(formats: string[]): boolean {
  return formats.some((f) => typeof f === "string" && f.toLowerCase() === "jpeg");
}

export function scanChoices(caps: Capabilities, mockDevice: boolean, selectedSource = "") {
  const hasSourceCapabilities = !mockDevice && caps.scanSources !== undefined;
  const sourceCapabilities = Array.isArray(caps.scanSources) ? caps.scanSources : [];
  const reportedSources = hasSourceCapabilities
    ? sourceCapabilities.map((source) => source?.paperSource)
    : caps.paperSources;
  const paperSources = [...new Set(reportedSources.filter((value): value is ScanPaperSource =>
      value === "feeder" || value === "flatbed" || value === "duplex",
    ))];
  const paperSource = pickOption(selectedSource, paperSources, mockDevice ? "feeder" : "flatbed");
  const source = hasSourceCapabilities
    ? sourceCapabilities.find((entry) => entry?.paperSource === paperSource)
    : caps;
  const selected = sourceCapabilities.find(s => s.paperSource === paperSource);
  const paper = selected?.paperSizes ?? (sourceCapabilities.length > 1 ? undefined : caps.scanPaperSizes);
  const names = selected?.paperSizes?.sizes.map(s => s.name) ?? selected?.pageSizes ?? paper?.sizes.map(s => s.name) ?? caps.pageSizes;
  const dpi = Array.isArray(source?.dpi) ? source.dpi : [];
  const colorModes = Array.isArray(source?.colorModes) ? source.colorModes : [];
  return {
    dpi: [...new Set(dpi.filter((value) => Number.isSafeInteger(value) && value > 0))],
    colorModes: [...new Set(colorModes.filter((value): value is ScanColorMode =>
      value === "grayscale" || value === "color" || (!mockDevice && value === "blackWhite"),
    ))],
    paperSources,
    paperSource,
    pageSizes: [...new Set(names)],
    ranges: paper?.customRanges ?? [],
  };
}

export function scanSubmitBlockedReason(
  caps: Capabilities | null,
  mockDevice = false,
  selectedSource?: string,
): string | null {
  if (!caps) return "请先刷新设备后再扫描";
  if (!supportsJpegScan(caps.formats)) return "当前设备不支持 JPEG 扫描";
  const choices = scanChoices(caps, mockDevice, selectedSource);
  if (!choices.paperSources.length) return "设备未报告受支持的进纸方式";
  if (!choices.dpi.length) return "当前进纸方式未报告受支持的分辨率";
  if (!choices.colorModes.length) return "当前进纸方式未报告受支持的色彩模式";
  if (!choices.pageSizes.length && !choices.ranges.length) return "该纸源未报告纸张尺寸";
  return null;
}

export function fitsRange(r: ReturnType<typeof scanChoices>["ranges"][number], width: number, height: number) {
  const axis = (v: number, min = 0, max: number, step?: number) => {
    if (!Number.isFinite(v) || v <= 0 || v < min || v > max) return false;
    if (!step) return true;
    const aligned = min + Math.round((v - min) / step) * step;
    return Math.abs(v - aligned) <= Number.EPSILON * v * 2;
  };
  return axis(width, r.minWidthMm, r.maxWidthMm, r.stepWidthMm) && axis(height, r.minHeightMm, r.maxHeightMm, r.stepHeightMm);
}

export function supportsRealScanOptions(caps: Capabilities, options: ScanOptions): boolean {
  const choices = scanChoices(caps, false, options.paperSource);
  const pageSize = typeof options.pageSize === "string" ? options.pageSize : options.pageSize?.name;
  return options.format === "jpeg" && supportsJpegScan(caps.formats) &&
    choices.dpi.some((value) => value === options.dpi) &&
    choices.colorModes.some((value) => value === options.colorMode) &&
    choices.paperSources.some((value) => value === options.paperSource) &&
    (pageSize ? choices.pageSizes.includes(pageSize) : choices.ranges.some(r => {
      const size = options.pageSize;
      return size && typeof size === "object" && "widthMm" in size && fitsRange(r, size.widthMm, size.heightMm);
    }));
}

export function resolvedPrintPaperTray(caps: Capabilities | null): string {
  return pickPaperTray(caps?.paperTrays);
}

