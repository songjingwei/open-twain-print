import type { Job } from "@open-twain-print/sdk";
import { describe, expect, it } from "vitest";
import { layerOffset as a4LayerOffset, layerSize as a4LayerSize, hasPaperAspectRatio as hasA4AspectRatio, overlayPairingWarning } from "./overlayGeometry";

const job: Job = {
  jobId: "job-1",
  kind: "scan",
  deviceId: "scanner",
  status: "completed",
  revision: 1,
  pageCount: 2,
  createdAt: "2026-01-01T00:00:00Z",
};
const first = { pageId: "first", sequence: 1 };
const second = { pageId: "second", sequence: 2 };

describe("overlay pairing", () => {
  it("requires a completed scan with the same count and contiguous page numbers", () => {
    expect(overlayPairingWarning(job, [first, second], 2)).toBeNull();
    expect(overlayPairingWarning(job, [first, second], 3)).toContain("扫描原卷 2 页，PDF 3 页");
    expect(overlayPairingWarning(job, [first, second], 1)).toContain("扫描原卷 2 页，PDF 1 页");
    expect(overlayPairingWarning(job, [first], 2)).toContain("扫描页列表不完整");
    expect(overlayPairingWarning(job, [first, { ...second, sequence: 3 }], 2)).toContain("页序异常");
    expect(overlayPairingWarning(job, [first, { ...second, sequence: 1 }], 2)).toContain("页序异常");
    expect(overlayPairingWarning({ ...job, status: "running" }, [first, second], 2)).toContain("尚未完成");
  });
});

describe("overlay geometry", () => {
  const points = (mm: number) => mm * 72 / 25.4;
  it("uses the selected A3 sheet for position and scale", () => {
    const media = {widthMm:297, heightMm:420};
    expect(a4LayerSize(points(297), points(420), media)).not.toBeNull();
    expect(a4LayerOffset({x:0, y:4.2}, media).top).toBe("1%");
  });
  it("uses 72 PDF points per inch and keeps accepted pages at actual size", () => {
    const size = a4LayerSize(points(210), points(297));
    expect(parseFloat(size!.width)).toBeCloseTo(100);
    expect(parseFloat(size!.height)).toBeCloseTo(100);
    const rounded = a4LayerSize(595, 842);
    expect(parseFloat(rounded!.width)).toBeCloseTo(595 * 25.4 / 72 / 210 * 100);
    expect(a4LayerSize(points(297), points(210))).toBeNull();
    expect(a4LayerSize(612, 792)).toBeNull();
    expect(a4LayerSize(NaN, 842)).toBeNull();
  });

  it("uses independent axes for signed millimetre offsets and checks scan aspect ratio", () => {
    const style = a4LayerOffset({ x: 10, y: -10 });
    expect(parseFloat(style.left) * 210 / 100).toBeCloseTo(10);
    expect(parseFloat(style.top) * 297 / 100).toBeCloseTo(-10);
    expect(hasA4AspectRatio(2480, 3508)).toBe(true);
    expect(hasA4AspectRatio(3508, 2480)).toBe(false);
    expect(hasA4AspectRatio(0, 0)).toBe(false);
  });
});
