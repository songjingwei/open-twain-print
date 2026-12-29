import { createRoot } from "solid-js";
import { OtpError, type Capabilities, type Device, type Job, type PrintTracking } from "@open-twain-print/sdk";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { DEVICE_STATUS_POLL_MS, useConsole } from "./useConsole";

const client = vi.hoisted(() => ({
  health: vi.fn(async () => ({ status: "ok", mode: "mock" })),
  version: vi.fn(async () => ({ version: "0.1.0", platform: "win-x64", flavor: "full" })),
  watch: vi.fn(() => () => {}),
  jobs: vi.fn<(kind: string) => Promise<Job[]>>(async () => []),
  discover: vi.fn<() => Promise<Device[]>>(),
  devices: vi.fn<() => Promise<Device[]>>(),
  deviceStatus: vi.fn(async (id: string): Promise<Device> => ({ deviceId: id, name: id, status: "online" })),
  printTracking: vi.fn<(id: string) => Promise<PrintTracking>>(async () => {
    throw new Error("printTracking not stubbed");
  }),
  scan: vi.fn(),
  print: vi.fn(),
  pages: vi.fn(async () => []),
  capabilities: vi.fn(async (id: string): Promise<Capabilities> => ({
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

const realScanner: Device = {
  deviceId: "real-1", name: "WIA scanner", status: "online", protocol: "wia",
  mock: false, canScan: true, canPrint: false,
};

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

  it("requires an explicit real scanner choice and drops it when the device disappears", async () => {
    client.discover.mockResolvedValueOnce([realScanner, scanner]);
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    const options = { dpi: 300, colorMode: "color", paperSource: "feeder", pageSize: "A4", format: "jpeg" } as const;
    try {
      await vi.waitFor(() => expect(c.device()?.deviceId).toBe(scanner.deviceId));
      expect(client.capabilities).not.toHaveBeenCalledWith(realScanner.deviceId);

      client.discover.mockResolvedValueOnce([realScanner]);
      await c.refreshDevices();
      expect(c.device()).toBeNull();
      await c.submitScan(options);
      expect(client.scan).not.toHaveBeenCalled();

      client.capabilities.mockResolvedValueOnce({
        dpi: [300, 900], colorModes: ["color", "grayscale"], paperSources: ["feeder", "flatbed"],
        pageSizes: ["A4"], formats: ["jpeg"],
        scanSources: [
          { paperSource: "feeder", dpi: [300], colorModes: ["color"] },
          { paperSource: "flatbed", dpi: [900], colorModes: ["grayscale"] },
        ],
      });
      c.selectDevice(realScanner.deviceId);
      await vi.waitFor(() => expect(c.capabilities()?.scanSources).toHaveLength(2));
      await c.submitScan({ ...options, dpi: 900 });
      await c.submitScan({ ...options, colorMode: "grayscale" });
      expect(client.scan).not.toHaveBeenCalled();

      client.discover.mockResolvedValueOnce([{ ...realScanner }]);
      const refresh = c.refreshDevices();
      await c.submitScan(options);
      expect(client.scan).not.toHaveBeenCalled();
      await refresh;
      expect(c.device()?.deviceId).toBe(realScanner.deviceId);
      await vi.waitFor(() => expect(c.capabilities()).not.toBeNull());
      client.scan.mockResolvedValueOnce({
        jobId: "scan-1", deviceId: realScanner.deviceId, kind: "scan", status: "accepted",
        revision: 1, pageCount: 0, createdAt: "2026-01-01T00:00:00Z",
      });
      await c.submitScan({ ...options, deviceId: scanner.deviceId, mockPages: 4, mockScenario: "jam", mockFaultPage: 2 });
      expect(client.scan).toHaveBeenCalledExactlyOnceWith({ ...options, deviceId: realScanner.deviceId }, expect.any(String));

      client.discover.mockResolvedValueOnce([scanner]);
      await c.refreshDevices();
      expect(c.device()?.deviceId).toBe(scanner.deviceId);
      client.discover.mockResolvedValueOnce([realScanner]);
      await c.refreshDevices();
      expect(c.device()).toBeNull();
      await c.submitScan(options);
      expect(client.scan).toHaveBeenCalledTimes(1);
    } finally {
      dispose();
    }
  });

  it("requires selection when a Mock device ID is replaced by a real scanner", async () => {
    client.discover.mockResolvedValueOnce([scanner]);
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.device()?.deviceId).toBe(scanner.deviceId));
      c.selectDevice(scanner.deviceId);
      client.discover.mockResolvedValueOnce([{ ...realScanner, deviceId: scanner.deviceId }]);
      await c.refreshDevices();
      expect(c.device()).toBeNull();
      expect(client.capabilities).toHaveBeenCalledTimes(1);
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

describe("device status polling", () => {
  it("polls the selected device every 4s without rewriting discovery objects", async () => {
    vi.useFakeTimers();
    let resolveStatus: ((device: Device) => void) | undefined;
    client.deviceStatus.mockImplementation((id: string) => new Promise<Device>((resolve) => {
      resolveStatus = resolve;
      queueMicrotask(() => resolve({
        deviceId: id, name: id, status: "idle",
        telemetry: {
          observedAt: "2026-01-01T00:00:00.000Z", source: "ipp", live: true,
          reasons: [], trays: [], supplies: [], acceptingJobs: true,
        },
      }));
    }));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.advanceTimersByTimeAsync(0);
      await Promise.resolve();
      await Promise.resolve();
      expect(c.device()?.deviceId).toBe("legacy");
      const listed = c.device();
      await Promise.resolve();
      expect(c.liveDevice()?.telemetry?.live).toBe(true);
      expect(client.deviceStatus).toHaveBeenCalledWith("legacy");
      const afterFirst = client.deviceStatus.mock.calls.length;
      expect(c.device()).toBe(listed);
      expect(c.liveDevice()?.status).toBe("idle");

      await vi.advanceTimersByTimeAsync(DEVICE_STATUS_POLL_MS - 1);
      expect(client.deviceStatus).toHaveBeenCalledTimes(afterFirst);
      await vi.advanceTimersByTimeAsync(1);
      await Promise.resolve();
      expect(client.deviceStatus).toHaveBeenCalledTimes(afterFirst + 1);
      void resolveStatus;

      client.capabilities.mockClear();
      c.selectDevice("scanner");
      await Promise.resolve();
      await Promise.resolve();
      expect(client.deviceStatus).toHaveBeenCalledWith("scanner");
      await Promise.resolve();
      await Promise.resolve();
      const afterCaps = client.capabilities.mock.calls.length;
      await vi.advanceTimersByTimeAsync(DEVICE_STATUS_POLL_MS);
      expect(client.capabilities).toHaveBeenCalledTimes(afterCaps);
      expect(c.device()).not.toBe(listed);
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });

  it("marks a previously live snapshot stale after a failed poll", async () => {
    vi.useFakeTimers();
    client.deviceStatus
      .mockResolvedValueOnce({
        deviceId: "legacy", name: "Legacy", status: "idle",
        telemetry: {
          observedAt: "2026-01-01T00:00:00.000Z", source: "ipp", live: true,
          reasons: [], trays: [], supplies: [],
        },
      })
      .mockRejectedValueOnce(new OtpError(500, "http.500", "status failed"));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.waitFor(() => expect(c.deviceStatus()?.telemetry?.live).toBe(true));
      await vi.advanceTimersByTimeAsync(4000);
      await Promise.resolve();
      await vi.waitFor(() => expect(c.deviceStatus()?.telemetry?.live).toBe(false));
      expect(c.device()?.status).toBe("online");
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });
});

describe("print tracking polling", () => {
  it("polls only the selected print job and ignores late snapshots", async () => {
    vi.useFakeTimers();
    client.printTracking.mockImplementation(async (id: string) => ({
      jobId: id, source: "windows", externalJobId: "1", state: "unavailable",
      reasons: [], impressionsCompleted: null, impressionsTotal: null,
      sheetsCompleted: null, sheetsTotal: null,
      observedAt: "2026-01-01T00:00:02.000Z", live: false,
    }));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.advanceTimersByTimeAsync(0);
      c.selectPrintJob("p-new");
      await Promise.resolve();
      await Promise.resolve();
      expect(client.printTracking).toHaveBeenCalledWith("p-new");
      const afterFirst = client.printTracking.mock.calls.length;
      await vi.advanceTimersByTimeAsync(2499);
      expect(client.printTracking).toHaveBeenCalledTimes(afterFirst);
      await vi.advanceTimersByTimeAsync(1);
      await Promise.resolve();
      expect(client.printTracking.mock.calls.at(-1)?.[0]).toBe("p-new");
      c.selectPrintJob("p-other");
      await Promise.resolve();
      await Promise.resolve();
      expect(client.printTracking).toHaveBeenCalledWith("p-other");
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });

  it("stops after 404 from an old Agent", async () => {
    vi.useFakeTimers();
    client.printTracking.mockRejectedValue(new OtpError(404, "http.404", "missing"));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.advanceTimersByTimeAsync(0);
      c.selectPrintJob("legacy-print");
      await Promise.resolve();
      await Promise.resolve();
      await vi.waitFor(() => expect(c.printTracking()?.state).toBe("unavailable"));
      const after = client.printTracking.mock.calls.length;
      await vi.advanceTimersByTimeAsync(5000);
      expect(client.printTracking).toHaveBeenCalledTimes(after);
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });

  it("stops polling when tracking is collapsed", async () => {
    vi.useFakeTimers();
    client.printTracking.mockImplementation(async (id: string) => ({
      jobId: id, source: "ipp", externalJobId: "123", state: "stopped",
      reasons: ["media-jam-error"], impressionsCompleted: 3, impressionsTotal: 7,
      sheetsCompleted: 1, sheetsTotal: 4,
      observedAt: "2026-01-01T00:00:02.000Z", live: true,
    }));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.advanceTimersByTimeAsync(0);
      c.selectPrintJob("p-jam");
      await Promise.resolve();
      await Promise.resolve();
      await vi.waitFor(() => expect(c.printTracking()?.state).toBe("stopped"));
      const after = client.printTracking.mock.calls.length;
      c.collapsePrintTracking();
      await vi.advanceTimersByTimeAsync(5000);
      expect(client.printTracking).toHaveBeenCalledTimes(after);
      expect(c.printTrackingCollapsed()).toBe(true);
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });

  it("keeps polling consecutive unknown snapshots while the agent job is running", async () => {
    vi.useFakeTimers();
    client.jobs.mockImplementation(async (kind): Promise<Job[]> => kind === "print"
      ? [{ jobId: "p-run", kind: "print", deviceId: "legacy", status: "running", revision: 1, pageCount: 0, createdAt: "2026-01-01T00:00:00Z" }]
      : []);
    client.printTracking.mockImplementation(async (id: string) => ({
      jobId: id, source: "ipp", externalJobId: "9", state: "unknown",
      reasons: [], impressionsCompleted: null, impressionsTotal: null,
      sheetsCompleted: null, sheetsTotal: null,
      observedAt: new Date().toISOString(), live: true,
    }));
    const { c, dispose } = createRoot((dispose) => ({ c: useConsole(), dispose }));
    try {
      await vi.advanceTimersByTimeAsync(0);
      c.selectPrintJob("p-run");
      await Promise.resolve();
      await Promise.resolve();
      await vi.waitFor(() => expect(c.printTracking()?.state).toBe("unknown"));
      const afterFirst = client.printTracking.mock.calls.length;
      await vi.advanceTimersByTimeAsync(2500 * 5);
      await Promise.resolve();
      expect(client.printTracking.mock.calls.length).toBeGreaterThan(afterFirst + 3);
    } finally {
      dispose();
      vi.useRealTimers();
    }
  });
});
