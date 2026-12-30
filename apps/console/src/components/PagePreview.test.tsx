import { afterEach, describe, expect, it, vi } from "vitest";
import { createRoot, createSignal } from "solid-js";
import { render } from "solid-js/web";
import type { Page } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { PagePreview } from "./PagePreview";
import { openOverlayPdf } from "../lib/overlayPdf";
import { bytesFromUrl, downloadBlob, mergeScanPagesToPdf } from "../lib/scanExport";

vi.mock("../lib/overlayPdf", () => ({ openOverlayPdf: vi.fn() }));
vi.mock("../lib/scanExport", () => ({
  bytesFromUrl: vi.fn(async (url: string) => new Uint8Array([url.length])),
  mergeScanPagesToPdf: vi.fn(async (pages: Uint8Array[]) => new Uint8Array([pages.length, 9])),
  downloadBlob: vi.fn(),
  encodeScanImage: vi.fn(),
}));

function localPdf() {
  const file = new File(["%PDF-1"], "marks.pdf", { type: "application/pdf" });
  return Object.assign(file, { arrayBuffer: async () => new ArrayBuffer(8) });
}

function loadScanImage() {
  const image = document.querySelector<HTMLImageElement>(".pp-overlay-original")!;
  Object.defineProperties(image, { naturalWidth: { value: 2100 }, naturalHeight: { value: 2970 } });
  image.dispatchEvent(new Event("load"));
  return image;
}

function tick() {
  return new Promise<void>((r) => queueMicrotask(() => r()));
}

function createMockConsole(opts?: {
  jobId?: string | null;
  pages?: Page[];
  previewUrls?: Record<string, string>;
  pageCount?: number;
  status?: string;
}) {
  const [selectedScanJobId, setSelectedScanJobId] = createSignal<string | null>(
    opts?.jobId === undefined ? "job-1" : opts.jobId,
  );
  const [pages, setPages] = createSignal<Page[]>(
    opts?.pages ?? [
      { pageId: "page-1", sequence: 1 },
      { pageId: "page-2", sequence: 2 },
    ],
  );
  const [previewUrls, setPreviewUrls] = createSignal<Record<string, string>>(
    opts?.previewUrls ?? {
      "page-1": "blob:preview-1",
      "page-2": "blob:preview-2",
    },
  );
  const [busy, setBusy] = createSignal<string | null>(null);
  const [status, setStatus] = createSignal(opts?.status ?? "completed");
  const [pageCount, setPageCount] = createSignal(opts?.pageCount);

  const c = {
    selectedScanJobId,
    scanJobs: () => selectedScanJobId() ? [{
      jobId: selectedScanJobId(),
      status: status(),
      pageCount: pageCount() ?? pages().length,
    }] : [],
    pages,
    previewUrls,
    busy,
  } as unknown as ConsoleStore;

  return {
    c,
    setSelectedScanJobId,
    setPages,
    setPreviewUrls,
    setBusy,
    setStatus,
    setPageCount,
  };
}

function pageLabel(): string {
  return document.querySelector(".pp-page-label")?.textContent?.trim() ?? "";
}

describe("PagePreview", () => {
  let dispose: (() => void) | undefined;

  afterEach(() => {
    dispose?.();
    dispose = undefined;
    document.body.innerHTML = "";
    vi.restoreAllMocks();
    vi.mocked(openOverlayPdf).mockReset();
  });

  it("matches page numbers, cancels stale rendering and updates layer controls without rerendering", async () => {
    const { c } = createMockConsole();
    const [offset, setOffset] = createSignal({ x: 0, y: 0 });
    let finishFirst!: () => void;
    const pending = new Promise<void>((resolve) => { finishFirst = resolve; });
    const cancelFirst = vi.fn();
    const renderFirst = vi.fn(() => ({ promise: pending, cancel: cancelFirst }));
    const renderSecond = vi.fn(() => ({ promise: Promise.resolve(), cancel: vi.fn() }));
    const getPage = vi.fn(async (number: number) => ({
      getViewport: () => ({ width: 210 * 72 / 25.4, height: 297 * 72 / 25.4 }),
      render: number === 1 ? renderFirst : renderSecond,
      cleanup: vi.fn(),
    }));
    const destroy = vi.fn(async () => {});
    vi.mocked(openOverlayPdf).mockReturnValue({
      promise: Promise.resolve({ numPages: 2, getPage }), destroy,
    } as unknown as ReturnType<typeof openOverlayPdf>);
    const file = localPdf();
    dispose = render(() => <PagePreview c={c} mode="print" pdf={file} offsetMm={offset()} />, document.body);
    expect(loadScanImage().alt).toBe("扫描第 1 页");
    await vi.waitFor(() => expect(renderFirst).toHaveBeenCalledTimes(1));
    expect(document.querySelector(".pp-overlay-marks canvas")).toBeNull();

    document.querySelector<HTMLButtonElement>('[aria-label="下一页"]')!.click();
    expect(pageLabel()).toBe("2 / 2");
    expect(loadScanImage().alt).toBe("扫描第 2 页");
    await vi.waitFor(() => expect(document.querySelector(".pp-overlay-marks canvas")).toBeTruthy());
    expect(cancelFirst).toHaveBeenCalledTimes(1);
    expect(getPage.mock.calls).toEqual([[1], [2]]);
    const canvas = document.querySelector<HTMLCanvasElement>(".pp-overlay-marks canvas")!;
    finishFirst();
    await tick();
    expect(document.querySelector(".pp-overlay-marks canvas")).toBe(canvas);

    setOffset({ x: 4.2, y: -5.94 });
    const range = document.querySelector<HTMLInputElement>('input[type="range"]')!;
    range.value = "60";
    range.dispatchEvent(new Event("input", { bubbles: true }));
    const layer = canvas.parentElement!;
    expect(parseFloat(layer.style.left)).toBeCloseTo(2);
    expect(parseFloat(layer.style.top)).toBeCloseTo(-2);
    expect(layer.style.opacity).toBe("0.4");
    const visibility = document.querySelector<HTMLInputElement>('input[type="checkbox"]')!;
    visibility.click();
    expect(document.querySelector(".pp-overlay-marks canvas")).toBeNull();
    visibility.click();
    expect(document.querySelector(".pp-overlay-marks canvas")).toBe(canvas);
    expect(renderSecond).toHaveBeenCalledTimes(1);

    const toggle = document.querySelector<HTMLButtonElement>(".pp-view-toggle")!;
    toggle.click();
    expect(document.querySelector("#pp-heading")?.textContent).toBe("普通 PDF 预览");
    expect(document.querySelector('object[type="application/pdf"]')).toBeTruthy();
    expect(destroy).toHaveBeenCalledOnce();
    expect(canvas.width).toBe(0);
    expect(toggle.textContent).toBe("叠加预览");
  });

  it("warns about mismatched counts and never renders overlapping page numbers", async () => {
    const { c } = createMockConsole();
    const getPage = vi.fn();
    vi.mocked(openOverlayPdf).mockReturnValue({
      promise: Promise.resolve({ numPages: 1, getPage }), destroy: vi.fn(async () => {}),
    } as unknown as ReturnType<typeof openOverlayPdf>);
    const file = localPdf();
    dispose = render(() => <PagePreview c={c} mode="print" pdf={file} offsetMm={{ x: 0, y: 0 }} />, document.body);
    await vi.waitFor(() => expect(document.querySelector('[role="alert"]')?.textContent).toContain("页数不一致"));
    expect(document.querySelector('[role="alert"]')?.textContent).toContain("扫描原卷 2 页，PDF 1 页");
    expect(loadScanImage().alt).toBe("扫描第 1 页");
    document.querySelector<HTMLButtonElement>('[aria-label="下一页"]')!.click();
    expect(loadScanImage().alt).toBe("扫描第 2 页");
    expect(getPage).not.toHaveBeenCalled();
    expect(document.querySelector(".pp-overlay-marks canvas")).toBeNull();
  });

  it("reports a PDF loading failure while keeping the original scan visible", async () => {
    const { c } = createMockConsole();
    vi.mocked(openOverlayPdf).mockImplementation(() => {
      throw new Error("invalid PDF");
    });
    const file = localPdf();
    dispose = render(() => <PagePreview c={c} mode="print" pdf={file} offsetMm={{ x: 0, y: 0 }} />, document.body);
    await vi.waitFor(() => expect(document.querySelector('[role="alert"]')?.textContent).toContain("无法读取 PDF"));
    expect(loadScanImage().alt).toBe("扫描第 1 页");
    expect(document.querySelector<HTMLButtonElement>(".pp-view-toggle")?.textContent).toBe("普通 PDF 预览");
  });

  it("stays on page 2 when more pages arrive, resets when scan job changes", async () => {
    const { c, setSelectedScanJobId, setPages, setPreviewUrls } =
      createMockConsole();
    const [mode] = createSignal<"scan" | "print">("scan");
    const [pdf] = createSignal<File | null>(null);

    dispose = createRoot((d) => {
      render(
        () => <PagePreview c={c} mode={mode()} pdf={pdf()} offsetMm={{ x: 0, y: 0 }} />,
        document.body,
      );
      return d;
    });

    const next = document.querySelector(
      '[aria-label="下一页"]',
    ) as HTMLButtonElement;
    next.click();
    await tick();
    expect(pageLabel()).toBe("2 / 2");

    setPages([
      { pageId: "page-1", sequence: 1 },
      { pageId: "page-2", sequence: 2 },
      { pageId: "page-3", sequence: 3 },
    ]);
    setPreviewUrls({
      "page-1": "blob:preview-1",
      "page-2": "blob:preview-2",
      "page-3": "blob:preview-3",
    });
    await tick();
    expect(pageLabel()).toBe("2 / 3");

    setSelectedScanJobId("job-2");
    setPages([{ pageId: "page-9", sequence: 1 }]);
    setPreviewUrls({ "page-9": "blob:preview-9" });
    await tick();
    expect(pageLabel()).toBe("1 / 1");
  });

  it("creates PDF object URL in print mode and revokes when leaving print or clearing file", async () => {
    const create = vi
      .spyOn(URL, "createObjectURL")
      .mockReturnValue("blob:pdf-test");
    const revoke = vi.spyOn(URL, "revokeObjectURL");

    const { c } = createMockConsole({ jobId: null, pages: [] });
    const [mode, setMode] = createSignal<"scan" | "print">("print");
    const [pdf, setPdf] = createSignal<File | null>(null);

    dispose = createRoot((d) => {
      render(
        () => <PagePreview c={c} mode={mode()} pdf={pdf()} offsetMm={{ x: 0, y: 0 }} />,
        document.body,
      );
      return d;
    });

    const file = new File(["%PDF-1"], "doc.pdf", {
      type: "application/pdf",
    });
    setPdf(file);
    await tick();
    expect(create).toHaveBeenCalled();
    expect(
      document.querySelector('object[type="application/pdf"]'),
    ).toBeTruthy();

    setMode("scan");
    await tick();
    expect(revoke).toHaveBeenCalledWith("blob:pdf-test");

    revoke.mockClear();
    create.mockClear();

    setMode("print");
    setPdf(file);
    await tick();
    expect(create).toHaveBeenCalled();

    setPdf(null);
    await tick();
    expect(revoke).toHaveBeenCalledWith("blob:pdf-test");
  });

  it("office print renders a PDF canvas without enabling overlay in regular printing", async () => {
    const { c } = createMockConsole();
    vi.mocked(openOverlayPdf).mockReturnValue({
      promise: new Promise(() => {}), destroy: vi.fn(async () => {}),
    } as unknown as ReturnType<typeof openOverlayPdf>);
    const file = localPdf();
    dispose = render(
      () => <PagePreview office c={c} mode="print" pdf={file} offsetMm={{ x: 0, y: 0 }} />,
      document.body,
    );
    await vi.waitFor(() => expect(openOverlayPdf).toHaveBeenCalledOnce());
    expect(document.querySelector("#pp-heading")?.textContent).toBe("打印预览");
    expect(document.querySelector(".pp-proof canvas")).toBeTruthy();
    expect(document.querySelector(".pp-view-toggle")).toBeNull();
  });

  it("office scan pages, saves current JPG, and merges a multi-page PDF in order", async () => {
    const { c, setBusy, setPageCount, setPreviewUrls, setSelectedScanJobId, setPages, setStatus } =
      createMockConsole({ pageCount: 3 });
    dispose = render(
      () => <PagePreview office c={c} mode="scan" pdf={null} offsetMm={{ x: 0, y: 0 }} />,
      document.body,
    );

    expect(pageLabel()).toBe("1 / 2");
    document.querySelector<HTMLButtonElement>('[aria-label="下一页"]')!.click();
    expect(pageLabel()).toBe("2 / 2");
    expect(document.querySelector("[role=\"alert\"]")?.textContent).toContain("尚未齐");
    expect(document.querySelector<HTMLButtonElement>('[aria-label="按顺序合并全部扫描页下载多页 PDF"]')?.disabled).toBe(true);

    setBusy("pages");
    await tick();
    expect(document.querySelector("[role=\"status\"]")?.textContent).toContain("尚未齐");

    setBusy(null);
    setPages([
      { pageId: "page-1", sequence: 1 },
      { pageId: "page-2", sequence: 2 },
      { pageId: "page-3", sequence: 3 },
    ]);
    setPreviewUrls({
      "page-1": "blob:preview-1",
      "page-2": "blob:preview-2",
      "page-3": "blob:preview-3",
    });
    setPageCount(3);
    await tick();
    expect(pageLabel()).toBe("2 / 3");
    expect(document.querySelector("[role=\"alert\"]")).toBeNull();

    const saveJpg = document.querySelector<HTMLButtonElement>('[aria-label="保存当前 JPG"]')!;
    const click = vi.fn();
    const a = { click, rel: "", href: "", download: "" } as unknown as HTMLAnchorElement;
    const createEl = vi.spyOn(document, "createElement").mockImplementation((tag) => {
      if (tag === "a") return a;
      return HTMLElement.prototype.constructor.call(document, tag);
    });
    saveJpg.click();
    expect(a.download).toBe("扫描第2页.jpg");
    expect(a.href).toBe("blob:preview-2");
    expect(click).toHaveBeenCalled();
    createEl.mockRestore();

    document.querySelector<HTMLButtonElement>('[aria-label="按顺序合并全部扫描页下载多页 PDF"]')!.click();
    expect(document.querySelector("[role=\"status\"]")?.textContent).toContain("正在生成多页 PDF");
    await vi.waitFor(() => expect(downloadBlob).toHaveBeenCalled());
    expect(bytesFromUrl).toHaveBeenNthCalledWith(1, "blob:preview-1");
    expect(bytesFromUrl).toHaveBeenNthCalledWith(2, "blob:preview-2");
    expect(bytesFromUrl).toHaveBeenNthCalledWith(3, "blob:preview-3");
    expect(mergeScanPagesToPdf).toHaveBeenCalledTimes(1);
    const blob = vi.mocked(downloadBlob).mock.calls[0]![0] as Blob;
    expect(blob.type).toBe("application/pdf");
    expect(vi.mocked(downloadBlob).mock.calls[0]![1]).toBe("job-1.pdf");

    vi.mocked(mergeScanPagesToPdf).mockReset();
    vi.mocked(mergeScanPagesToPdf).mockImplementation(() => new Promise(() => {}));
    document.querySelector<HTMLButtonElement>('[aria-label="按顺序合并全部扫描页下载多页 PDF"]')!.click();
    await tick();
    expect(document.querySelector("[role=\"status\"]")?.textContent).toContain("正在生成多页 PDF");
    setSelectedScanJobId("job-2");
    setPages([{ pageId: "page-9", sequence: 1 }]);
    setPreviewUrls({ "page-9": "blob:preview-9" });
    setPageCount(1);
    await tick();
    expect(pageLabel()).toBe("1 / 1");
    expect(document.querySelector("[role=\"status\"]")?.textContent ?? "").not.toContain("正在生成");

    vi.mocked(mergeScanPagesToPdf).mockReset();
    vi.mocked(mergeScanPagesToPdf).mockRejectedValue(new Error("写入失败"));
    document.querySelector<HTMLButtonElement>('[aria-label="按顺序合并全部扫描页下载多页 PDF"]')!.click();
    await vi.waitFor(() =>
      expect(document.querySelector("[role=\"alert\"]")?.textContent ?? "").toContain("写入失败"),
    );

    setStatus("failed");
    setPageCount(2);
    await tick();
    expect(document.querySelector("[role=\"alert\"]")?.textContent).toContain("扫描失败");
    expect(document.querySelector<HTMLButtonElement>('[aria-label="按顺序合并全部扫描页下载多页 PDF"]')?.disabled).toBe(true);
  });
});
