import { describe, expect, it } from "vitest";
import type { Capabilities } from "../hooks/useConsole";
import { scanOptionsFromForm, type ScanFormState } from "./ScanPanel";

const caps: Capabilities = {
  dpi: [300],
  colorModes: ["grayscale"],
  paperSources: ["feeder"],
  pageSizes: ["A4"],
  formats: ["jpeg"],
  paperTrays: ["byPassTray"],
  maxPages: 50,
};

describe("scanOptionsFromForm", () => {
  const baseForm = (): ScanFormState => ({
    dpi: 300,
    colorMode: "grayscale",
    mockPages: 3,
    jpegQuality: 85,
    mockScenario: "jam",
    mockFaultPage: 2,
  });

  it("returns null when JPEG is not supported", () => {
    const opts = scanOptionsFromForm(baseForm(), 50, {
      mockDevice: true,
      caps: { ...caps, formats: ["png"] },
    });
    expect(opts).toBeNull();
  });

  it("omits mock fields for non-mock device", () => {
    const opts = scanOptionsFromForm(baseForm(), 50, {
      mockDevice: false,
      caps,
    });
    expect(opts?.mockPages).toBeUndefined();
    expect(opts).not.toHaveProperty("mockScenario");
    expect(opts).not.toHaveProperty("mockFaultPage");
    expect(opts?.paperSource).toBe("feeder");
  });

  it("uses selected advertised source and falls back to advertised DPI and color", () => {
    const context = {
      mockDevice: false,
      mockScanScenarios: ["jam"],
      caps: { ...caps, dpi: [200, 600], colorModes: ["blackWhite"], paperSources: ["feeder", "flatbed"] },
    };
    expect(scanOptionsFromForm(baseForm(), 50, context)).toEqual({
      dpi: 200, colorMode: "blackWhite", paperSource: "flatbed",
      pageSize: { name: "A4" }, format: "jpeg", jpegQuality: 85,
    });
    expect(scanOptionsFromForm({ ...baseForm(), dpi: 600, paperSource: "feeder" }, 50, context))
      .toMatchObject({ dpi: 600, paperSource: "feeder" });
    expect(scanOptionsFromForm(baseForm(), 50, { ...context, caps: { ...context.caps, paperSources: [] } }))
      .toBeNull();
  });

  it("omits mockScenario when capability list is undeclared", () => {
    const opts = scanOptionsFromForm(baseForm(), 50, {
      mockDevice: true,
      caps,
    });
    expect(opts?.mockPages).toBe(3);
    expect(opts?.mockScenario).toBeUndefined();
  });

  it("sends declared fault scenario and fault page", () => {
    const opts = scanOptionsFromForm(baseForm(), 50, {
      mockDevice: true,
      mockScanScenarios: ["normal", "jam", "busy"],
      caps,
    });
    expect(opts?.mockScenario).toBe("jam");
    expect(opts?.mockFaultPage).toBe(2);
  });

  it("sends busy without fault page", () => {
    const form = { ...baseForm(), mockScenario: "busy" as const };
    const opts = scanOptionsFromForm(form, 50, {
      mockDevice: true,
      mockScanScenarios: ["normal", "busy"],
      caps,
    });
    expect(opts?.mockScenario).toBe("busy");
    expect(opts?.mockFaultPage).toBeUndefined();
  });
});

