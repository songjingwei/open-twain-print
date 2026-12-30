import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import { afterEach, expect, it, vi } from "vitest";
import type { ConsoleStore } from "../hooks/useConsole";
import { ControlPanel } from "./ControlPanel";

vi.mock("../lib/pdfFile", () => ({
  pdfPrecheck: () => null,
  validatePdfFile: async () => null,
}));

afterEach(() => {
  vi.restoreAllMocks();
  document.body.replaceChildren();
});

const caps = {
  dpi: [], colorModes: [], paperSources: [], pageSizes: [], formats: [],
  paperTrays: ["default"], maxPages: 50,
  printOptions: {
    mediaSizes: [{ widthMm: 210, heightMm: 297 }],
    scalingModes: ["none"],
    copies: { min: 1, max: 9 },
    duplex: [false],
    color: [false],
    offsetMm: { min: -10, max: 10 },
  },
};

function mount(opts: {
  office?: boolean;
  mock?: boolean;
  name?: string;
  copies?: number;
  submitPrint: ReturnType<typeof vi.fn>;
}) {
  const pdf = new File(["%PDF-1.4"], "sample.pdf", { type: "application/pdf" });
  const [file] = createSignal<File | null>(pdf);
  const c = {
    device: () => ({
      deviceId: opts.mock ? "mock" : "real",
      name: opts.name ?? "Test printer",
      status: "online",
      mock: opts.mock === true,
      canPrint: true,
    }),
    capabilities: () => caps,
    serviceOk: () => true,
    mode: () => "print" as const,
    refreshingDevices: () => false,
    busy: () => null,
    scanJobs: () => [],
    selectedScanJobId: () => null,
    mockMarksPdf: vi.fn(),
    submitScan: vi.fn(),
    submitPrint: opts.submitPrint,
  } as unknown as ConsoleStore;
  const dispose = render(() => (
    <ControlPanel
      c={c}
      office={opts.office}
      mode="print"
      onMode={vi.fn()}
      pdf={file()}
      onPdf={vi.fn()}
      printForm={{ offsetX: 0, offsetY: 0, copies: opts.copies ?? 3, mockScenario: "" }}
      onPrintChange={vi.fn()}
    />
  ), document.body);
  return { dispose, primary: () => document.querySelector<HTMLButtonElement>(".ctl-primary")! };
}

it("asks to confirm a real print with device, file and copies, and cancel does not submit", () => {
  const submitPrint = vi.fn();
  const confirm = vi.spyOn(window, "confirm").mockReturnValue(false);
  const { dispose, primary } = mount({ submitPrint, copies: 3 });
  try {
    primary().click();
    expect(confirm).toHaveBeenCalledTimes(1);
    expect(confirm.mock.calls[0]![0]).toMatch(/Test printer.*sample.pdf/);
    expect(confirm.mock.calls[0]![0]).toMatch(/3 份/);
    expect(submitPrint).not.toHaveBeenCalled();
  } finally {
    dispose();
  }
});

it("submits a real print after confirm in the office view", () => {
  const submitPrint = vi.fn();
  const { dispose, primary } = mount({ office: true, submitPrint, copies: 2, name: "Office printer" });
  try {
    const dialog = document.querySelector<HTMLDialogElement>(".ofc-printDialog")!;
    dialog.showModal = () => { dialog.open = true; };
    dialog.close = () => { dialog.open = false; };
    expect(primary().textContent).toContain("开始打印");
    primary().click();
    expect(dialog.open).toBe(true);
    expect(dialog.textContent).toContain("Office printer");
    expect(dialog.textContent).toContain("sample.pdf");
    expect(dialog.textContent).toContain("2 份");
    expect(submitPrint).not.toHaveBeenCalled();
    dialog.querySelector<HTMLButtonElement>(".ctl-primary")!.click();
    expect(dialog.open).toBe(false);
    expect(submitPrint).toHaveBeenCalledTimes(1);
    expect(submitPrint.mock.calls[0]![1]).toMatchObject({ copies: 2, color: false });
  } finally {
    dispose();
  }
});

it("does not confirm mock prints in either view", () => {
  const submitPrint = vi.fn();
  const confirm = vi.spyOn(window, "confirm").mockReturnValue(false);
  const debug = mount({ mock: true, submitPrint });
  try {
    debug.primary().click();
    expect(confirm).not.toHaveBeenCalled();
    expect(submitPrint).toHaveBeenCalledTimes(1);
  } finally {
    debug.dispose();
  }

  submitPrint.mockClear();
  const office = mount({ office: true, mock: true, submitPrint });
  try {
    office.primary().click();
    expect(confirm).not.toHaveBeenCalled();
    expect(submitPrint).toHaveBeenCalledTimes(1);
  } finally {
    office.dispose();
  }
});
