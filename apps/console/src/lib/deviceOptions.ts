import type { Capabilities } from "../hooks/useConsole";

export function pickPaperTray(trays: string[] | undefined): string {
  if (!trays?.length) return "byPassTray";
  return trays.includes("byPassTray") ? "byPassTray" : trays[0]!;
}

export function pickPaperSource(sources: string[]): string {
  if (!sources.length) return "feeder";
  return sources.includes("feeder") ? "feeder" : sources[0]!;
}

export function pickPageSizeName(pageSizes: string[]): string {
  const a4 = pageSizes.find((s) => s.toUpperCase() === "A4");
  return a4 ?? pageSizes[0] ?? "A4";
}

export function supportsJpegScan(formats: string[]): boolean {
  return formats.some((f) => f.toLowerCase() === "jpeg");
}

export function scanSubmitBlockedReason(
  caps: Capabilities | null,
): string | null {
  if (!caps) return "请先刷新设备后再扫描";
  if (!supportsJpegScan(caps.formats)) {
    return "当前设备不支持 JPEG 扫描";
  }
  return null;
}

export function resolvedScanFixedOptions(caps: Capabilities) {
  return {
    paperSource: pickPaperSource(caps.paperSources),
    pageSizeName: pickPageSizeName(caps.pageSizes),
    format: "jpeg" as const,
  };
}

export function resolvedPrintPaperTray(caps: Capabilities | null): string {
  return pickPaperTray(caps?.paperTrays);
}

