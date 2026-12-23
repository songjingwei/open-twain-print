import type { Job, Page, PrintOffsetMm } from "@open-twain-print/sdk";

export const A4 = { widthMm: 210, heightMm: 297 } as const;
const MM_PER_POINT = 25.4 / 72;

export function overlayPairingWarning(job: Job | undefined, pages: Page[], pdfPages: number): string | null {
  if (!job || job.status !== "completed") return "扫描任务尚未完成，无法确认逐页对应关系。";
  if (job.pageCount !== pdfPages) {
    return `页数不一致：扫描原卷 ${job.pageCount} 页，PDF ${pdfPages} 页。已暂停叠加预览。`;
  }
  if (pages.length !== pdfPages || pages.some((page, i) => page.sequence !== i + 1)) {
    return "扫描页列表不完整或页序异常，无法逐页叠加。";
  }
  return null;
}

export function a4LayerSize(widthPt: number, heightPt: number) {
  const widthMm = widthPt * MM_PER_POINT;
  const heightMm = heightPt * MM_PER_POINT;
  // Allow sub-millimetre rounding in common PDF generators.
  if (!(Math.abs(widthMm - A4.widthMm) <= 1 && Math.abs(heightMm - A4.heightMm) <= 1)) return null;
  return { width: `${100 * widthMm / A4.widthMm}%`, height: `${100 * heightMm / A4.heightMm}%` };
}

export function a4LayerOffset(offset: PrintOffsetMm) {
  return { left: `${100 * offset.x / A4.widthMm}%`, top: `${100 * offset.y / A4.heightMm}%` };
}

export function hasA4AspectRatio(width: number, height: number): boolean {
  return Math.abs(width / height / (A4.widthMm / A4.heightMm) - 1) <= 0.01;
}
