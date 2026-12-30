import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { Device, Job } from "@open-twain-print/sdk";
import { afterEach, expect, it, vi } from "vitest";
import { App } from "./App";
import { useConsole, type Capabilities, type ConsoleStore } from "./hooks/useConsole";

vi.mock("./hooks/useConsole", () => ({ useConsole: vi.fn() }));
vi.mock("./lib/pdfFile", () => ({ validatePdfFile: async () => null }));
vi.mock("./lib/overlayPdf", () => ({ openOverlayPdf: vi.fn() }));

function enterDebug() {
  window.location.hash = "#console";
}

const updateMocks = {
  appVersion: () => "",
  update: () => null,
  updateBusy: () => false,
  checkUpdate: vi.fn(),
  applyUpdate: vi.fn(),
};

afterEach(() => {
  window.location.hash = "";
  document.body.replaceChildren();
});

it("opens history originals from print mode even with no PDF or when a sample is cleared", async () => {
  enterDebug();
  const [mode, setMode] = createSignal<"scan" | "print">("print");
  const [selectedScanJobId, selectScanJob] = createSignal<string | null>(null);
  const device = { deviceId: "mock", name: "Mock", status: "online", mock: true };
  const jobs: Job[] = ["new", "old"].map((id, index) => ({
    jobId: id, kind: "scan", deviceId: device.deviceId, status: "completed", pageCount: 1,
    revision: 1, createdAt: `2026-01-0${2 - index}T00:00:00Z`,
  }));
  vi.mocked(useConsole).mockReturnValue({ ...updateMocks, 
    mode, setMode, selectedScanJobId, selectScanJob,
    device: () => device, devices: () => [device], availableDevices: () => [device], refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, capabilities: () => null, lastRefreshAt: () => null,
    scanJobs: () => jobs, printJobs: () => [],
    pages: () => selectedScanJobId() ? [{ pageId: selectedScanJobId(), sequence: 1 }] : [],
    previewUrls: () => ({ new: "blob:new", old: "blob:old" }),
    mockMarksPdf: async () => new Blob(["%PDF-1.4"], { type: "application/pdf" }),
    deleteJob: vi.fn(),
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  expect(document.querySelector(".otp-officeLink")?.textContent).toBe("办公客户端");
  const heading = () => document.querySelector("#pp-heading")?.textContent;
  const history = () => [...document.querySelectorAll<HTMLButtonElement>(".jh-link")]
    .filter((button) => button.textContent?.includes("预览"));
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
  enterDebug();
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
  vi.mocked(useConsole).mockReturnValue({ ...updateMocks, 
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

it("requires selection and uses only the reported controls for a real scanner", () => {
  enterDebug();
  const scanner: Device = {
    deviceId: "naps2-scanner", name: "Office scanner", status: "online", protocol: "escl",
    canScan: true, canPrint: false, mock: false,
  };
  const [device, setDevice] = createSignal<Device | null>(null);
  const [caps, setCaps] = createSignal<Capabilities>({
    dpi: [200, 600], colorModes: ["blackWhite", "auto"], paperSources: ["feeder", "flatbed", "unknown"],
    pageSizes: ["A4"], formats: ["jpeg"], paperTrays: [], maxPages: 50, mockScanScenarios: ["jam"],
    scanSources: [
      { paperSource: "flatbed", dpi: [200], colorModes: ["blackWhite"] },
      { paperSource: "feeder", dpi: [300, 600], colorModes: ["color"] },
    ],
  });
  const submitScan = vi.fn();
  vi.mocked(useConsole).mockReturnValue({ ...updateMocks, 
    mode: () => "scan", device, devices: () => [scanner], availableDevices: () => [scanner],
    selectDevice: (id: string) => { if (id === scanner.deviceId) setDevice(scanner); },
    capabilities: () => device() && caps(), refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, lastRefreshAt: () => null,
    scanJobs: () => [], printJobs: () => [], selectedScanJobId: () => null,
    pages: () => [], previewUrls: () => ({}), submitScan,
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  const primary = () => document.querySelector<HTMLButtonElement>(".ctl-primary")!;
  const scan = document.querySelector("#ctl-panel-scan")!;
  const radio = (label: string) => Array.from(scan.querySelectorAll<HTMLButtonElement>('[role="radio"]'))
    .find((button) => button.textContent?.trim() === label)!;
  try {
    expect(primary().disabled).toBe(true);
    const select = document.querySelector<HTMLSelectElement>('select[aria-label="选择扫描设备"]')!;
    expect(select.value).toBe("");
    select.value = scanner.deviceId;
    select.dispatchEvent(new Event("change", { bubbles: true }));
    expect(document.querySelector(".otp-deviceMeta")?.textContent).toContain("eSCL");
    expect(primary().textContent).toContain("开始真实扫描");
    expect(scan.textContent).not.toMatch(/模拟页数|模拟场景|故障页|unknown|auto|300 DPI/);
    expect(scan.querySelector(".ctl-summary-line")?.textContent).toMatch(/A4.*JPEG/);
    expect(radio("平板").getAttribute("aria-checked")).toBe("true");
    expect(radio("黑白").getAttribute("aria-checked")).toBe("true");
    expect(radio("600 DPI")).toBeUndefined();
    radio("自动进纸器（ADF）").click();
    expect(radio("黑白")).toBeUndefined();
    expect(radio("彩色").getAttribute("aria-checked")).toBe("true");
    radio("600 DPI").click();
    primary().click();
    expect(submitScan).toHaveBeenCalledExactlyOnceWith({
      dpi: 600, colorMode: "color", paperSource: "feeder", pageSize: { name: "A4" },
      format: "jpeg", jpegQuality: 85,
    });

    setCaps((previous) => ({ ...previous, scanSources: [] }));
    expect(scan.querySelector('[role="alert"]')?.textContent).toContain("进纸方式");
    expect(primary().disabled).toBe(true);
  } finally {
    dispose();
  }
});

it("defaults to the office home and keeps print form mounted when opening jobs", async () => {
  window.location.hash = "";
  const [mode, setMode] = createSignal<"scan" | "print">("scan");
  const mock = { deviceId: "mock-printer", name: "Mock printer", status: "online", mock: true, canPrint: true };
  const real = { deviceId: "real-1", name: "Office printer", status: "online", mock: false, canPrint: true };
  const submitPrint = vi.fn();
  const [jobs, setJobs] = createSignal<Job[]>([]);
  vi.mocked(useConsole).mockReturnValue({ ...updateMocks, 
    mode, setMode,
    device: () => mock, devices: () => [mock, real], availableDevices: () => [mock, real],
    selectDevice: vi.fn(), refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, lastRefreshAt: () => null,
    capabilities: () => ({
      dpi: [], colorModes: [], paperSources: [], pageSizes: [], formats: [], paperTrays: ["default", "Tray 1"],
      maxPages: 50,
      printOptions: { mediaSizes: [{ widthMm: 210, heightMm: 297 }], scalingModes: ["none"], copies: { min: 1, max: 9 }, duplex: [false, true], color: [true, false], offsetMm: { min: -10, max: 10 } },
    }),
    scanJobs: () => [], printJobs: jobs, selectedScanJobId: () => null,
    pages: () => [], previewUrls: () => ({}), submitPrint,
    mockMarksPdf: async () => new Blob(["%PDF-1.4"], { type: "application/pdf" }),
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  try {
    expect(document.querySelector(".ofc-app")).not.toBeNull();
    expect(document.querySelector("#ctl-tab-scan")).toBeNull();
    expect(document.body.textContent).toContain("OpenTwainPrint");
    expect(document.body.textContent).toMatch(/模拟设备，不会实际扫描或打印/);
    expect(document.body.textContent).toMatch(/请手选真机/);
    expect(document.body.textContent).not.toContain("协议");
    expect(document.body.textContent).toContain("套印校准");
    expect(document.body.textContent).not.toContain("模拟场景");

    document.querySelectorAll<HTMLButtonElement>(".ofc-navBtn")[1]!.click();
    expect(mode()).toBe("print");
    expect(document.querySelector("#ctl-print-copies")).not.toBeNull();
    expect(document.querySelector("#ctl-print-tray")).not.toBeNull();
    expect(document.getElementById("ctl-print-color-label")).not.toBeNull();
    expect(document.getElementById("ctl-print-duplex-label")).not.toBeNull();

    document.querySelectorAll<HTMLButtonElement>(".ofc-navBtn")[2]!.click();
    expect(mode()).toBe("print");
    expect(document.querySelector(".ofc-workspace")?.hasAttribute("hidden")).toBe(true);
    expect(document.querySelector("#ctl-print-copies")).not.toBeNull();

    document.querySelectorAll<HTMLButtonElement>(".ofc-navBtn")[1]!.click();
    expect(mode()).toBe("print");
    expect(document.querySelector(".ofc-workspace")?.hasAttribute("hidden")).toBe(false);
    expect(document.querySelector("#ctl-print-file")).not.toBeNull();

    setJobs([{
      jobId: "p1", kind: "print", deviceId: mock.deviceId, status: "running", pageCount: 2,
      revision: 1, createdAt: "2026-01-02T00:00:00Z",
    }]);
    expect(document.querySelector(".ofc-progress")?.textContent).toMatch(/打印执行中.*已处理 2 页/);
  } finally {
    dispose();
  }
});

it("keeps job progress next to jam, out-of-paper and resume actions", () => {
  window.location.hash = "";
  const mock = { deviceId: "mock-printer", name: "Mock printer", status: "online", mock: true, canPrint: true, canScan: true };
  const failed: Job = {
    jobId: "s-jam", kind: "scan", deviceId: mock.deviceId, status: "failed", pageCount: 3,
    revision: 4, createdAt: "2026-01-02T00:00:00Z", errorCode: "device.paperJam",
    progress: { stage: "scanning", current: 3, total: null },
  };
  const paused: Job = {
    jobId: "p-pause", kind: "print", deviceId: mock.deviceId, status: "paused", pageCount: 1,
    revision: 3, createdAt: "2026-01-02T00:01:00Z", errorCode: "device.outOfPaper",
    progress: { stage: "spooling", current: 1, total: 4 },
  };
  const unknown: Job = {
    ...paused, jobId: "p-unknown", status: "unknown", errorCode: "print.outcomeUnknown",
    progress: { stage: "submitting", current: 0, total: null },
  };
  const resumePrint = vi.fn();
  vi.mocked(useConsole).mockReturnValue({ ...updateMocks, 
    mode: () => "print", setMode: vi.fn(),
    device: () => mock, devices: () => [mock], availableDevices: () => [mock],
    selectDevice: vi.fn(), refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, lastRefreshAt: () => null,
    capabilities: () => null, selectedScanJobId: () => null,
    pages: () => [], previewUrls: () => ({}), resumePrint, cancelJob: vi.fn(), deleteJob: vi.fn(),
    scanJobs: () => [failed], printJobs: () => [paused, unknown],
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  try {
    expect(document.querySelector(".ofc-progress")?.textContent).toBe("打印已暂停 · 已送队列 1/4 页 · 缺纸");
    document.querySelectorAll<HTMLButtonElement>(".ofc-navBtn")[2]!.click();
    const rows = [...document.querySelectorAll(".jh-row")];
    const scan = rows.find((row) => row.textContent?.includes("已扫描 3 面"));
    expect(scan?.textContent).toContain("卡纸");
    expect(scan?.textContent).toContain("删除");
    const print = rows.find((row) => row.textContent?.includes("已送队列 1/4 页"));
    expect(print?.textContent).toContain("缺纸");
    const resume = [...print!.querySelectorAll("button")].find((button) => button.textContent?.includes("补纸继续"));
    expect(resume).toBeDefined();
    expect([...print!.querySelectorAll("button")].some((button) => button.textContent === "跟踪出纸")).toBe(true);
    expect(print?.querySelector(".jh-tracking")).toBeNull();
    resume!.click();
    expect(resumePrint).toHaveBeenCalledExactlyOnceWith(paused.jobId);
    const unknownRow = rows.find((row) => row.textContent?.includes("正在提交（页数未知）"));
    expect(unknownRow?.textContent).toContain("请勿重复提交");
    expect(unknownRow?.textContent).not.toContain("补纸继续");
  } finally {
    dispose();
  }
});

it("puts print tracking on a full-width row and labels agent completion as submitted", () => {
  window.location.hash = "";
  const mock = { deviceId: "mock-printer", name: "Mock printer", status: "online", mock: true, canPrint: true };
  const job: Job = {
    jobId: "p1", kind: "print", deviceId: mock.deviceId, status: "completed", pageCount: 0,
    revision: 4, createdAt: "2026-01-02T00:00:00Z",
    progress: { stage: "submitted", current: 3, total: null },
  };
  const tracking = {
    jobId: "p1", source: "ipp" as const, externalJobId: "123", state: "stopped" as const,
    reasons: ["media-jam-error"], impressionsCompleted: 3, impressionsTotal: 7,
    sheetsCompleted: 1, sheetsTotal: 4, observedAt: "2026-01-02T00:00:01Z", live: true,
  };
  const collapsePrintTracking = vi.fn();
  vi.mocked(useConsole).mockReturnValue({
    ...updateMocks,
    mode: () => "print", setMode: vi.fn(),
    device: () => mock, devices: () => [mock], availableDevices: () => [mock],
    selectDevice: vi.fn(), refreshingDevices: () => false,
    serviceOk: () => true, serviceMode: () => "mock", wsState: () => "connected",
    busy: () => null, error: () => null, lastRefreshAt: () => null,
    capabilities: () => null, selectedScanJobId: () => null, selectedPrintJobId: () => job.jobId,
    printTracking: () => tracking, printTrackingCollapsed: () => false,
    pages: () => [], previewUrls: () => ({}), collapsePrintTracking,
    refreshPrintTracking: vi.fn(), selectPrintJob: vi.fn(), cancelJob: vi.fn(), deleteJob: vi.fn(),
    scanJobs: () => [], printJobs: () => [job],
  } as unknown as ConsoleStore);

  const dispose = render(() => <App />, document.body);
  try {
    document.querySelectorAll<HTMLButtonElement>(".ofc-navBtn")[2]!.click();
    const row = document.querySelector(".jh-row")!;
    const trackingBox = row.querySelector(".jh-tracking")!;
    expect(row.textContent).toContain("已提交");
    expect(row.querySelector(".jh-col-status")?.textContent).not.toContain("已完成");
    expect(trackingBox.textContent).toContain("已停止");
    expect(trackingBox.classList.contains("jh-tracking--fault")).toBe(true);
    expect(getComputedStyle(trackingBox).gridArea === "tracking" || trackingBox.className).toContain("jh-tracking");
    const collapse = [...trackingBox.querySelectorAll("button")].find((button) => button.textContent === "收起");
    expect(collapse).toBeDefined();
    collapse!.click();
    expect(collapsePrintTracking).toHaveBeenCalledTimes(1);
    const actions = row.querySelector(".jh-col-actions")!;
    expect(actions.compareDocumentPosition(trackingBox) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  } finally {
    dispose();
  }
});
