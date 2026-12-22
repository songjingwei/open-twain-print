import { describe, expect, it } from "vitest";
import type { Capabilities } from "../hooks/useConsole";
import {
  pickPaperSource,
  pickPageSizeName,
  resolvedPrintPaperTray,
  resolvedScanFixedOptions,
  scanSubmitBlockedReason,
  supportsJpegScan,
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

describe("resolvedScanFixedOptions", () => {
  it("uses capability lists for fixed scan fields", () => {
    expect(
      resolvedScanFixedOptions(
        caps({
          paperSources: ["flatbed"],
          pageSizes: ["Letter", "A4"],
        }),
      ),
    ).toEqual({
      paperSource: "flatbed",
      pageSizeName: "A4",
      format: "jpeg",
    });
  });
});

describe("scanSubmitBlockedReason", () => {
  it("blocks when JPEG is not supported", () => {
    expect(
      scanSubmitBlockedReason(caps({ formats: ["tiff"] })),
    ).toMatch(/JPEG/);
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

