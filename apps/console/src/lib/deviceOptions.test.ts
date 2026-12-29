import { describe, expect, it } from "vitest";
import type { Capabilities } from "../hooks/useConsole";
import {
  pickPaperSource,
  pickPageSizeName,
  resolvedPrintPaperTray,
  scanChoices,
  scanSubmitBlockedReason,
  supportsJpegScan,
  supportsRealScanOptions,
} from "./deviceOptions";

const caps = (partial: Partial<Capabilities>): Capabilities => ({
  dpi: [300],
  colorModes: ["grayscale"],
  paperSources: ["feeder"],
  pageSizes: ["A4"],
  formats: ["jpeg"],
  paperTrays: ["byPassTray"],
  maxPages: 50,
  ...partial,
});

describe("scanChoices", () => {
  it("limits real scan choices to supported values declared by the device", () => {
    expect(scanChoices(caps({
      dpi: [0, 600, 600, -1, 10.5],
      colorModes: ["auto", "blackWhite"],
      paperSources: ["unknown", "flatbed"],
      pageSizes: ["Letter", "A4"],
    }), false)).toEqual({
      dpi: [600],
      colorModes: ["blackWhite"],
      paperSources: ["flatbed"],
      paperSource: "flatbed",
      pageSizes: ["Letter", "A4"],
      ranges: [],
    });
  });
});

describe("scanSubmitBlockedReason", () => {
  it("blocks when JPEG is not supported", () => {
    expect(
      scanSubmitBlockedReason(caps({ formats: ["tiff"] })),
    ).toMatch(/JPEG/);
  });

  it.each<[Partial<Capabilities>, string]>([
    [{ dpi: [] }, "分辨率"],
    [{ colorModes: ["auto"] }, "色彩"],
    [{ paperSources: [] }, "进纸"],
    [{ paperSources: ["unknown"] }, "进纸"],
    [{ pageSizes: [] }, "纸张尺寸"],
  ])("blocks scanning when real capabilities are incomplete (%j)", (partial, label) => {
    expect(scanSubmitBlockedReason(caps(partial))).toContain(label);
  });
});

describe("source-specific scanner capabilities", () => {
  const deviceCaps = caps({
    dpi: [200, 600], colorModes: ["color", "blackWhite"], paperSources: ["feeder", "flatbed"],
    scanSources: [
      { paperSource: "flatbed", dpi: [600], colorModes: ["color"] },
      { paperSource: "feeder", dpi: [200], colorModes: ["blackWhite"] },
    ],
  });
  const adfSettings = {
    paperSource: "feeder", dpi: 200, colorMode: "blackWhite", format: "jpeg", pageSize: "A4",
  } as const;

  it("checks DPI and color against the requested source", () => {
    expect(supportsRealScanOptions(deviceCaps, adfSettings)).toBe(true);
    expect(supportsRealScanOptions(deviceCaps, { ...adfSettings, dpi: 600 })).toBe(false);
    expect(supportsRealScanOptions(deviceCaps, { ...adfSettings, colorMode: "color" })).toBe(false);
    expect(supportsRealScanOptions(deviceCaps, { ...adfSettings, paperSource: "flatbed" })).toBe(false);
  });

  it("uses global capabilities only when source capabilities are omitted", () => {
    expect(supportsRealScanOptions({ ...deviceCaps, scanSources: undefined }, adfSettings)).toBe(true);
    expect(supportsRealScanOptions({ ...deviceCaps, scanSources: [] }, adfSettings)).toBe(false);
    const partialCaps = { ...deviceCaps, scanSources: [{ paperSource: "feeder", dpi: [], colorModes: ["color"] }] };
    expect(scanSubmitBlockedReason(partialCaps, false, "feeder")).toContain("分辨率");
  });
});

describe("resolvedPrintPaperTray", () => {
  it("matches printOptions paperTray pick", () => {
    const c = caps({ paperTrays: ["tray1", "tray2"] });
    expect(resolvedPrintPaperTray(c)).toBe("tray1");
    expect(pickPaperSource(["feeder"])).toBe("feeder");
    expect(pickPageSizeName(["A4"])).toBe("A4");
    expect(supportsJpegScan(["jpeg"])).toBe(true);
  });
});

