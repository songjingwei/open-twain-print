import { createSignal } from "solid-js";
import { render } from "solid-js/web";
import { expect, it, vi } from "vitest";
import type { ConsoleStore } from "../hooks/useConsole";
import { PrintPanel } from "./PrintPanel";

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
