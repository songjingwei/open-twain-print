import { createRoot } from "solid-js";
import { OtpError, type Device } from "@open-twain-print/sdk";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { useConsole } from "./useConsole";

const client = vi.hoisted(() => ({
  health: vi.fn(async () => ({ status: "ok", mode: "mock" })),
  watch: vi.fn(() => () => {}),
  jobs: vi.fn(async () => []),
  discover: vi.fn<() => Promise<Device[]>>(),
  devices: vi.fn<() => Promise<Device[]>>(),
  scan: vi.fn(),
  print: vi.fn(),
  capabilities: vi.fn(async (id: string) => ({
    dpi: [300], colorModes: ["color"], paperSources: ["feeder"], pageSizes: ["A4"],
    formats: id === "printer" ? [] : ["jpeg"], paperTrays: id === "scanner" ? [] : ["byPassTray"],
  })),
}));

vi.mock("@open-twain-print/sdk", async (importOriginal) => ({
  ...await importOriginal<typeof import("@open-twain-print/sdk")>(),
  createClient: () => client,
}));

const legacy: Device = { deviceId: "legacy", name: "Legacy", status: "online" };
const scanner: Device = { deviceId: "scanner", name: "Mock scanner", status: "online", mock: true, canScan: true, canPrint: false };
const printer: Device = { deviceId: "printer", name: "Mock printer", status: "online", mock: true, canScan: false, canPrint: true };
const queue: Device = { deviceId: "windows-1", name: "Windows queue", status: "offline", discoveryOnly: true, canScan: false, canPrint: false };

beforeEach(() => {
  vi.clearAllMocks();
  client.discover.mockImplementation(async () => [legacy, scanner, printer].map((dev) => ({ ...dev })));
  client.devices.mockResolvedValue([legacy]);
});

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
      client.capabilities.mockClear();
      await c.refreshDevices();
      expect(c.device()?.deviceId).toBe("printer");
      expect(client.capabilities).toHaveBeenCalledExactlyOnceWith("printer");
      expect(client.devices).not.toHaveBeenCalled();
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

  it("shows Windows queues in print mode and keeps them out of job submission", async () => {
    client.discover.mockResolvedValueOnce([queue, scanner, printer]);
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.device()?.deviceId).toBe("scanner"));
      expect(c.availableDevices().map((d) => d.deviceId)).toEqual(["scanner"]);
      c.setMode("print");
      expect(c.availableDevices().map((d) => d.deviceId)).toEqual(["windows-1", "printer"]);
      expect(c.device()?.deviceId).toBe("printer");
      await vi.waitFor(() => expect(c.capabilities()).not.toBeNull());

      c.selectDevice(queue.deviceId);
      expect(c.capabilities()).toBeNull();
      expect(client.capabilities).not.toHaveBeenCalledWith(queue.deviceId);
      await c.submitPrint(new Blob(["pdf"]), {});
      expect(client.print).not.toHaveBeenCalled();

      client.discover.mockResolvedValueOnce([{ ...queue, status: "online", canScan: true }, printer]);
      await c.refreshDevices();
      expect(c.device()?.status).toBe("online");
      c.setMode("scan");
      expect(c.device()?.deviceId).toBe(queue.deviceId);
      await c.submitScan({});
      expect(client.scan).not.toHaveBeenCalled();
      expect(client.capabilities).not.toHaveBeenCalledWith(queue.deviceId);

      c.setMode("print");
      client.discover.mockResolvedValueOnce([printer]);
      await c.refreshDevices();
      expect(c.device()?.deviceId).toBe("printer");
    } finally {
      dispose();
    }
  });

  it.each([404, 405])("uses GET when discovery returns %i", async (status) => {
    client.discover.mockRejectedValueOnce(new OtpError(status, `http.${status}`, "Unavailable"));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.devices()).toEqual([legacy]));
      expect(client.devices).toHaveBeenCalledTimes(1);
      expect(c.lastRefreshAt()).toBeInstanceOf(Date);
      expect(c.error()).toBeNull();
    } finally {
      dispose();
    }
  });

  it("preserves the last list after discovery fails and lets the user retry", async () => {
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.devices()).toHaveLength(3));
      const previousRefresh = c.lastRefreshAt();
      client.discover.mockRejectedValueOnce(new OtpError(500, "http.500", "Discovery failed"));
      await c.refreshDevices();
      expect(client.devices).not.toHaveBeenCalled();
      expect(c.devices()).toEqual([legacy, scanner, printer]);
      expect(c.error()).toBe("Discovery failed");
      expect(c.lastRefreshAt()).toBe(previousRefresh);
      expect(c.refreshingDevices()).toBe(false);

      await c.refreshDevices();
      expect(c.lastRefreshAt()).not.toBe(previousRefresh);
      expect(c.error()).toBeNull();
    } finally {
      dispose();
    }
  });
});
