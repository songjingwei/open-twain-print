import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import { expect, it, vi } from "vitest";
import type { ConsoleStore } from "../hooks/useConsole";
import { PrintPanel, printOptionsFromForm, type PrintFormState } from "./PrintPanel";

vi.mock("../lib/pdfFile", () => ({ validatePdfFile: async () => null }));

it("matches a completed scan and drops only generated samples when switching scans", async () => {
  const [id, setId] = createSignal("a");
  const [pdf, setPdf] = createSignal<File | null>(null);
  const mockMarksPdf = vi.fn(async () => new Blob(["%PDF-1.4"], { type: "application/pdf" }));
  const c = {
    device: () => ({ mock: true }),
    capabilities: () => null,
    scanJobs: () => [{ jobId: "a", pageCount: 3, status: "completed" }],
    selectedScanJobId: id,
    mockMarksPdf,
  } as unknown as ConsoleStore;
  const dispose = render(() => (
    <PrintPanel c={c} pdf={pdf()} onPdf={setPdf} disabled={false}
      form={{ offsetX: 0, offsetY: 0, mockScenario: "" }} onChange={vi.fn()}
      fileError={null} onFileError={vi.fn()} validating={false} onValidating={vi.fn()} />
  ), document.body);
  try {
    document.querySelector<HTMLButtonElement>(".ctl-sample")!.click();
    await vi.waitFor(() => expect(pdf()?.name).toContain("3页"));
    expect(mockMarksPdf).toHaveBeenCalledWith(3);
    setId("b");
    expect(pdf()).toBeNull();
    expect(document.querySelector(".ctl-sample")?.textContent).toContain("1 页");
    const uploaded = new File(["%PDF-1.4"], "user.pdf");
    setPdf(uploaded);
    setId("a");
    expect(pdf()).toBe(uploaded);
  } finally {
    dispose();
  }
});

it("allows selecting a declared printer paper tray and falls back to default", () => {
  const caps = {
    dpi: [], colorModes: [], paperSources: [], pageSizes: [], formats: [],
    paperTrays: ["default", "Tray 1", "Bypass Tray"], maxPages: 50,
  };
  const onChange = vi.fn();
  const c = {
    device: () => ({ mock: false }),
    capabilities: () => caps,
    scanJobs: () => [],
    selectedScanJobId: () => null,
    mockMarksPdf: vi.fn(),
  } as unknown as ConsoleStore;
  const dispose = render(() => (
    <PrintPanel c={c} pdf={null} onPdf={vi.fn()} disabled={false}
      form={{ offsetX: 0, offsetY: 0, paperTray: "Tray 1", mockScenario: "" }} onChange={onChange}
      fileError={null} onFileError={vi.fn()} validating={false} onValidating={vi.fn()} />
  ), document.body);
  try {
    const select = document.querySelector<HTMLSelectElement>("#ctl-print-tray");
    expect(select).not.toBeNull();
    expect(Array.from(select!.options).map((o) => o.value)).toEqual(["default", "Tray 1", "Bypass Tray"]);
    expect(select!.value).toBe("Tray 1");
    select!.value = "Bypass Tray";
    select!.dispatchEvent(new Event("change", { bubbles: true }));
    expect(onChange).toHaveBeenCalledWith({ paperTray: "Bypass Tray" });
  } finally {
    dispose();
  }

  expect(printOptionsFromForm(
    { offsetX: 0, offsetY: 0, paperTray: "Bypass Tray", mockScenario: "" },
    { mockDevice: false, caps },
  ).paperTray).toBe("Bypass Tray");

  expect(printOptionsFromForm(
    { offsetX: 0, offsetY: 0, paperTray: "Unknown Tray", mockScenario: "" },
    { mockDevice: false, caps },
  ).paperTray).toBe("default");
});

it("exposes copies, color and duplex only when the printer advertises a choice", () => {
  const caps = {
    dpi: [], colorModes: [], paperSources: [], pageSizes: [], formats: [],
    paperTrays: ["default"], maxPages: 50,
    printOptions: {
      mediaSizes: [{ widthMm: 210, heightMm: 297 }],
      scalingModes: ["none"],
      copies: { min: 1, max: 5 },
      duplex: [false, true],
      color: [true, false],
      offsetMm: { min: -10, max: 10 },
    },
  };
  const onChange = vi.fn();
  const c = {
    device: () => ({ mock: true }),
    capabilities: () => caps,
    scanJobs: () => [],
    selectedScanJobId: () => null,
    mockMarksPdf: vi.fn(),
  } as unknown as ConsoleStore;
  const dispose = render(() => (
    <PrintPanel office c={c} pdf={null} onPdf={vi.fn()} disabled={false}
      form={{ offsetX: 0, offsetY: 0, copies: 2, duplex: true, color: false, mockScenario: "busy" }} onChange={onChange}
      fileError={null} onFileError={vi.fn()} validating={false} onValidating={vi.fn()} />
  ), document.body);
  try {
    expect(document.querySelector(".ctl-sample")).toBeNull();
    expect(document.querySelector(".ctl-calibrate")).not.toBeNull();
    expect(document.querySelector(".ctl-calibrate")?.hasAttribute("open")).toBe(false);
    expect(document.querySelector("#ctl-off-x")).not.toBeNull();
    expect(document.querySelector("#ctl-off-y")).not.toBeNull();
    expect(document.body.textContent).toContain("套印校准");
    expect(document.querySelector("#ctl-print-scenario-label")).toBeNull();
    expect(document.querySelector<HTMLInputElement>("#ctl-print-copies")!.value).toBe("2");
    expect(document.body.textContent).toContain("彩色");
    expect(document.body.textContent).toContain("双面");
  } finally {
    dispose();
  }

  expect(printOptionsFromForm(
    { offsetX: 0, offsetY: 0, copies: 4, duplex: true, color: false, mockScenario: "" },
    { mockDevice: false, caps },
  )).toMatchObject({ copies: 4, duplex: true, color: false });

  expect(printOptionsFromForm(
    { offsetX: 0, offsetY: 0, copies: 99, mockScenario: "" },
    { mockDevice: false, caps },
  ).copies).toBe(5);
});

it("shows 0 for both offsets, then syncs after parent reset", async () => {
  const [form, setForm] = createSignal<PrintFormState>({
    offsetX: 0, offsetY: 0, copies: 1, mockScenario: "" as const, paperTray: "tray-1",
  });
  const c = {
    device: () => ({ mock: true, deviceId: "mock-printer" }),
    capabilities: () => ({
      dpi: [], colorModes: [], paperSources: [], pageSizes: [], formats: [],
      paperTrays: ["byPassTray", "tray-1"], maxPages: 50,
      printOptions: {
        mediaSizes: [{ widthMm: 210, heightMm: 297 }],
        scalingModes: ["none"], copies: { min: 1, max: 9 }, duplex: [false], color: [false],
        offsetMm: { min: -10, max: 10 },
      },
    }),
    scanJobs: () => [], selectedScanJobId: () => null, mockMarksPdf: vi.fn(),
  } as unknown as ConsoleStore;
  const dispose = render(() => (
    <PrintPanel c={c} pdf={null} onPdf={vi.fn()} disabled={false}
      form={form()} onChange={(patch) => setForm((prev) => ({ ...prev, ...patch }))}
      fileError={null} onFileError={vi.fn()} validating={false} onValidating={vi.fn()} />
  ), document.body);
  try {
    const x = document.querySelector<HTMLInputElement>("#ctl-off-x")!;
    const y = document.querySelector<HTMLInputElement>("#ctl-off-y")!;
    await vi.waitFor(() => {
      expect(x.value).toBe("0");
      expect(y.value).toBe("0");
    });
    x.value = "-1.2";
    x.dispatchEvent(new Event("input", { bubbles: true }));
    x.dispatchEvent(new Event("blur", { bubbles: true }));
    expect(form().offsetX).toBe(-1.2);
    expect(x.value).toBe("-1.2");
    setForm((prev) => ({ ...prev, paperTray: "byPassTray", offsetX: 0, offsetY: 0 }));
    await vi.waitFor(() => expect(x.value).toBe("0"));
    expect(y.value).toBe("0");
    x.value = "2";
    x.dispatchEvent(new Event("input", { bubbles: true }));
    x.dispatchEvent(new Event("blur", { bubbles: true }));
    expect(form().offsetX).toBe(2);
    document.querySelector<HTMLButtonElement>('[aria-label="删除校准"]')
      ?? document.querySelectorAll<HTMLButtonElement>(".ctl-quiet")[2]!;
    const reset = [...document.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent === "归零")!;
    reset.click();
    await vi.waitFor(() => expect(x.value).toBe("0"));
    expect(y.value).toBe("0");
  } finally {
    dispose();
  }
});
