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
    expect(opts?.mockScenario).toBeUndefined();
    expect(opts?.paperSource).toBe("feeder");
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

