import { createRoot } from "solid-js";
import { describe, expect, it, vi } from "vitest";
import { useConsole } from "./useConsole";

const client = vi.hoisted(() => ({
  health: vi.fn(async () => ({ status: "ok", mode: "mock" })),
  watch: vi.fn(() => () => {}),
  jobs: vi.fn(async () => []),
  discover: vi.fn(async () => [
    { deviceId: "legacy" },
    { deviceId: "scanner", canScan: true, canPrint: false },
    { deviceId: "printer", canScan: false, canPrint: true },
  ]),
  capabilities: vi.fn(async (id: string) => ({
    dpi: [300], colorModes: ["color"], paperSources: ["feeder"], pageSizes: ["A4"],
    formats: id === "printer" ? [] : ["jpeg"], paperTrays: id === "scanner" ? [] : ["byPassTray"],
  })),
}));

vi.mock("@open-twain-print/sdk", () => ({ createClient: () => client }));

describe("console device selection", () => {
  it("keeps compatible devices separate across mode switches and discovery", async () => {
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.device()?.deviceId).toBe("legacy"));
      expect(c.availableDevices().map((d) => d.deviceId)).toEqual(["legacy", "scanner"]);
      c.selectDevice("scanner");
      await vi.waitFor(() => expect(c.capabilities()?.paperTrays).toEqual([]));
      c.setMode("print");
      expect(c.availableDevices().map((d) => d.deviceId)).toEqual(["legacy", "printer"]);
      c.selectDevice("printer");
      c.selectDevice("scanner");
      expect(c.device()?.deviceId).toBe("printer");
      await c.refreshDevices();
      expect(c.device()?.deviceId).toBe("printer");
      c.setMode("scan");
      expect(c.device()?.deviceId).toBe("scanner");
      await vi.waitFor(() => expect(c.capabilities()?.formats).toEqual(["jpeg"]));
      c.setMode("print");
      expect(c.device()?.deviceId).toBe("printer");
      await vi.waitFor(() => expect(c.capabilities()?.formats).toEqual([]));
    } finally {
      dispose();
    }
  });
});
