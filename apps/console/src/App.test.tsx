import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { Device, Job } from "@open-twain-print/sdk";
import { expect, it, vi } from "vitest";
import { App } from "./App";
import { useConsole, type ConsoleStore } from "./hooks/useConsole";

vi.mock("./hooks/useConsole", () => ({ useConsole: vi.fn() }));
vi.mock("./lib/pdfFile", () => ({ validatePdfFile: async () => null }));
vi.mock("./lib/overlayPdf", () => ({ openOverlayPdf: vi.fn() }));

it("opens history originals from print mode even with no PDF or when a sample is cleared", async () => {
  const [mode, setMode] = createSignal<"scan" | "print">("print");
  const [selectedScanJobId, selectScanJob] = createSignal<string | null>(null);
  const device = { deviceId: "mock", name: "Mock", status: "online", mock: true };
  const jobs: Job[] = ["new", "old"].map((id, index) => ({
    jobId: id, kind: "scan", deviceId: device.deviceId, status: "completed", pageCount: 1,
    revision: 1, createdAt: `2026-01-0${2 - index}T00:00:00Z`,
  }));
  vi.mocked(useConsole).mockReturnValue({
    mode, setMode, selectedScanJobId, selectScanJob,
    device: () => device, devices: () => [device], availableDevices: () => [device], refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, capabilities: () => null, lastRefreshAt: () => null,
    scanJobs: () => jobs, printJobs: () => [],
    pages: () => selectedScanJobId() ? [{ pageId: selectedScanJobId(), sequence: 1 }] : [],
    previewUrls: () => ({ new: "blob:new", old: "blob:old" }),
    mockMarksPdf: async () => new Blob(["%PDF-1.4"], { type: "application/pdf" }),
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  const heading = () => document.querySelector("#pp-heading")?.textContent;
  const history = () => document.querySelectorAll<HTMLButtonElement>(".jh-link");
  const source = () => document.querySelector<HTMLImageElement>(".pp-image")?.getAttribute("src");
  const enterPrint = () => document.querySelector<HTMLButtonElement>("#ctl-tab-print")!.click();
  document.querySelector<HTMLDivElement>(".otp-previewAnchor")!.scrollIntoView = vi.fn();
  try {
    history()[0].click();
    expect(heading()).toBe("扫描预览");
    expect(source()).toBe("blob:new");

    enterPrint();
    document.querySelector<HTMLButtonElement>(".ctl-sample")!.click();
    await vi.waitFor(() => expect(heading()).toBe("套印叠加预览"));
    document.querySelector<HTMLButtonElement>(".pp-view-toggle")!.click();
    expect(heading()).toBe("普通 PDF 预览");
    history()[1].click();
    expect(heading()).toBe("扫描预览");
    expect(source()).toBe("blob:old");

    enterPrint();
    expect(heading()).toBe("打印预览");
    expect(document.querySelector(".ctl-file-name")).toBeNull();
  } finally {
    dispose();
  }
});

it("refreshes and displays a Windows queue while retaining Mock printing", async () => {
  const mock: Device = { deviceId: "mock-01", name: "Mock", status: "online", mock: true };
  const queue: Device = {
    deviceId: "windows-1", name: "Office printer", status: "offline", discoveryOnly: true,
    connectionType: "network", protocol: "IPP", manufacturer: "Example", model: "Laser 200",
    driverName: "IPP Class Driver",
  };
  const [devices, setDevices] = createSignal([mock]);
  const [deviceId, selectDevice] = createSignal(mock.deviceId);
  const refreshDevices = vi.fn(() => setDevices([mock, queue]));
  const submitPrint = vi.fn();
  vi.mocked(useConsole).mockReturnValue({
    mode: () => "print", device: () => devices().find((dev) => dev.deviceId === deviceId()),
    devices, availableDevices: devices, selectDevice, refreshDevices, refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, lastRefreshAt: () => null,
    capabilities: () => ({
      dpi: [300], colorModes: [], paperSources: [], pageSizes: [], formats: [], paperTrays: [], maxPages: 50,
    }),
    scanJobs: () => [], printJobs: () => [], selectedScanJobId: () => null,
    pages: () => [], previewUrls: () => ({}), submitPrint,
    mockMarksPdf: async () => new Blob(["%PDF-1.4"], { type: "application/pdf" }),
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  const primary = () => document.querySelector<HTMLButtonElement>(".ctl-primary")!;
  try {
    document.querySelector<HTMLButtonElement>(".otp-deviceRefresh")!.click();
    expect(refreshDevices).toHaveBeenCalledTimes(1);
    const select = document.querySelector<HTMLSelectElement>('select[aria-label="选择打印设备"]')!;
    expect(select.value).toBe(mock.deviceId);
    expect(Array.from(select.querySelectorAll("optgroup"), (group) => group.label))
      .toEqual(["模拟设备", "发现的队列（仅查看）"]);
    document.querySelector<HTMLButtonElement>(".ctl-sample")!.click();
    await vi.waitFor(() => expect(primary().disabled).toBe(false));

    select.value = queue.deviceId;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    const deviceStrip = document.querySelector(".otp-deviceStrip")!;
    expect(deviceStrip.querySelector(".otp-deviceStatus")?.textContent).toBe("离线");
    expect(deviceStrip.textContent).toContain("仅供查看 · 无法提交作业");
    expect(Array.from(deviceStrip.querySelectorAll("dd"), (value) => value.textContent))
      .toEqual(["网络", "IPP", "Example", "Laser 200", "IPP Class Driver"]);
    expect(primary().disabled).toBe(true);
    primary().click();
    expect(submitPrint).not.toHaveBeenCalled();

    select.value = mock.deviceId;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    expect(primary().disabled).toBe(false);
    primary().click();
    expect(submitPrint).toHaveBeenCalledTimes(1);
  } finally {
    dispose();
  }
});
