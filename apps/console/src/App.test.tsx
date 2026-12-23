import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { Job } from "@open-twain-print/sdk";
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
    device: () => device, devices: () => [device], availableDevices: () => [device],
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
