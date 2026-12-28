import { afterEach, describe, expect, it, vi } from "vitest";
import {
  A4_PORTRAIT_PT,
  DOWNLOAD_REVOKE_MS,
  bytesFromUrl,
  downloadBlob,
  fitImageOnA4,
  mergeScanPagesToPdf,
  scanImageKind,
} from "./scanExport";

const jpg = new Uint8Array([0xff, 0xd8, 0xff, 0x01]);
const png = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x01]);

/** 1×1 JPEG, valid for pdf-lib embedJpg. */
const TINY_JPEG = Uint8Array.from(
  atob(
    "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAABAAEDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAj/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFQEBAQAAAAAAAAAAAAAAAAAAAAX/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIQAxAAAAGf/8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPwB//9k=",
  ),
  (ch) => ch.charCodeAt(0),
);

function mockPdfLib(size = { width: 2480, height: 3508 }) {
  const order: string[] = [];
  const embedJpg = vi.fn(async (bytes: Uint8Array) => {
    order.push(`jpg:${bytes[3] ?? 0}`);
    return { ...size };
  });
  const embedPng = vi.fn(async (bytes: Uint8Array) => {
    order.push(`png:${bytes[8] ?? 0}`);
    return { width: 3508, height: 2480 };
  });
  const drawImage = vi.fn();
  const addPage = vi.fn(() => ({ drawImage }));
  const save = vi.fn(async () => new Uint8Array([1, 2, 3, 4]));
  const create = vi.fn(async () => ({ embedJpg, embedPng, addPage, save }));
  vi.doMock("pdf-lib", () => ({
    PDFDocument: { create },
    PageSizes: { A4: [A4_PORTRAIT_PT.width, A4_PORTRAIT_PT.height] },
  }));
  return { order, embedJpg, embedPng, addPage, drawImage, save, create };
}

describe("scanExport", () => {
  afterEach(() => {
    vi.restoreAllMocks();
    vi.useRealTimers();
    vi.resetModules();
    vi.doUnmock("pdf-lib");
  });

  it("classifies JPEG and PNG magic bytes", () => {
    expect(scanImageKind(jpg)).toBe("jpg");
    expect(scanImageKind(png)).toBe("png");
    expect(scanImageKind(new Uint8Array([0, 1, 2]))).toBeNull();
  });

  it("fits a 300dpi A4 scan onto portrait A4 without cropping", () => {
    const box = fitImageOnA4(2480, 3508);
    expect(box.width).toBeLessThanOrEqual(A4_PORTRAIT_PT.width + 1e-6);
    expect(box.height).toBeLessThanOrEqual(A4_PORTRAIT_PT.height + 1e-6);
    expect(Math.max(box.width / A4_PORTRAIT_PT.width, box.height / A4_PORTRAIT_PT.height))
      .toBeCloseTo(1, 3);
    expect(box.x).toBeGreaterThanOrEqual(-1e-6);
    expect(box.y).toBeGreaterThanOrEqual(-1e-6);
    expect(box.x + box.width).toBeLessThanOrEqual(A4_PORTRAIT_PT.width + 1e-6);
    expect(box.y + box.height).toBeLessThanOrEqual(A4_PORTRAIT_PT.height + 1e-6);
    expect(box.width / box.height).toBeCloseTo(2480 / 3508, 5);
  });

  it("letterboxes a landscape scan on portrait A4", () => {
    const box = fitImageOnA4(3508, 2480);
    expect(box.width).toBeCloseTo(A4_PORTRAIT_PT.width, 4);
    expect(box.height).toBeLessThan(A4_PORTRAIT_PT.height);
    expect(box.x).toBeCloseTo(0, 4);
    expect(box.y).toBeCloseTo((A4_PORTRAIT_PT.height - box.height) / 2, 4);
  });

  it("reads bytes from a URL and rejects failed fetches", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce({ ok: true, arrayBuffer: async () => jpg.buffer.slice(jpg.byteOffset, jpg.byteOffset + jpg.byteLength) })
      .mockResolvedValueOnce({ ok: false });
    vi.stubGlobal("fetch", fetchMock);
    await expect(bytesFromUrl("blob:page-1")).resolves.toEqual(jpg);
    await expect(bytesFromUrl("blob:missing")).rejects.toThrow("无法读取扫描页图像");
  });

  it("embeds pages on A4 in order and returns the saved PDF", async () => {
    const lib = mockPdfLib();
    vi.resetModules();
    const { mergeScanPagesToPdf: merge, fitImageOnA4: fit } = await import("./scanExport");
    const out = await merge([jpg, png, new Uint8Array([0xff, 0xd8, 0xff, 0x09])]);
    expect(lib.create).toHaveBeenCalledTimes(1);
    expect(lib.order).toEqual(["jpg:1", "png:1", "jpg:9"]);
    expect(lib.addPage).toHaveBeenCalledTimes(3);
    expect(lib.addPage).toHaveBeenNthCalledWith(1, [A4_PORTRAIT_PT.width, A4_PORTRAIT_PT.height]);
    expect(lib.drawImage.mock.calls[0]![1]).toEqual(fit(2480, 3508));
    expect(lib.drawImage.mock.calls[1]![1]).toEqual(fit(3508, 2480));
    expect(out).toEqual(new Uint8Array([1, 2, 3, 4]));
  });

  it("writes a real PDF whose pages are ISO A4 portrait", async () => {
    const bytes = await mergeScanPagesToPdf([TINY_JPEG, TINY_JPEG]);
    const { PDFDocument, PageSizes } = await import("pdf-lib");
    const doc = await PDFDocument.load(bytes);
    expect(doc.getPageCount()).toBe(2);
    for (const page of doc.getPages()) {
      const { width, height } = page.getSize();
      expect(width).toBeCloseTo(PageSizes.A4[0], 2);
      expect(height).toBeCloseTo(PageSizes.A4[1], 2);
      expect(width).toBeCloseTo(A4_PORTRAIT_PT.width, 2);
      expect(height).toBeCloseTo(A4_PORTRAIT_PT.height, 2);
    }
  }, 30_000);

  it("rejects empty lists and unknown image bytes", async () => {
    mockPdfLib();
    vi.resetModules();
    const { mergeScanPagesToPdf: merge } = await import("./scanExport");
    await expect(merge([])).rejects.toThrow("没有可导出的扫描页");
    await expect(merge([new Uint8Array([1, 2, 3, 4])])).rejects.toThrow("扫描页不是 JPEG 或 PNG");
  });

  it("downloads a blob and revokes the object URL after Edge can start the download", () => {
    vi.useFakeTimers();
    const create = vi.spyOn(URL, "createObjectURL").mockReturnValue("blob:dl");
    const revoke = vi.spyOn(URL, "revokeObjectURL");
    const click = vi.fn();
    const a = { click, rel: "", href: "", download: "" } as unknown as HTMLAnchorElement;
    vi.spyOn(document, "createElement").mockReturnValue(a);
    downloadBlob(new Blob(["x"]), "scan.pdf");
    expect(create).toHaveBeenCalled();
    expect(a.download).toBe("scan.pdf");
    expect(a.href).toBe("blob:dl");
    expect(click).toHaveBeenCalled();
    expect(revoke).not.toHaveBeenCalled();
    vi.advanceTimersByTime(DOWNLOAD_REVOKE_MS - 1);
    expect(revoke).not.toHaveBeenCalled();
    vi.advanceTimersByTime(1);
    expect(revoke).toHaveBeenCalledWith("blob:dl");
  });
});
