import type { PDFDocumentProxy } from "pdfjs-dist";
import { PDF_MAX_BYTES } from "./pdfFile";

export const printGrids = { 1: [1, 1], 2: [1, 2], 4: [2, 2], 6: [2, 3], 9: [3, 3] } as const;
export type PagesPerSheet = keyof typeof printGrids;

export function selectPrintPages(range: string, count: number): number[] {
  if (!range.trim()) return Array.from({ length: count }, (_, index) => index);
  const pages = new Set<number>();
  for (const part of range.replaceAll("，", ",").split(",")) {
    const match = /^\s*(\d+)(?:\s*-\s*(\d+))?\s*$/.exec(part);
    const first = Number(match?.[1]);
    const last = Number(match?.[2] ?? first);
    if (!match || first < 1 || last < first || last > count) throw new Error(`请输入 1–${count} 以内的页码，例如 1,3-5。`);
    for (let page = first; page <= last; page++) pages.add(page - 1);
  }
  return [...pages].sort((a, b) => a - b);
}

export type PrintSource = {
  file: File;
  image?: ImageBitmap;
  pdf?: PDFDocumentProxy;
  pageCount: number;
  dispose: () => void;
};

export async function loadPrintSource(file: File, overprint: boolean): Promise<PrintSource> {
  if (!file.size || file.size > PDF_MAX_BYTES) throw new Error(`${file.name} 的大小须在 1 字节到 10 MB 之间。`);
  const bytes = new Uint8Array(await file.arrayBuffer());
  if (new TextDecoder().decode(bytes.subarray(0, 5)) === "%PDF-") {
    const { openOverlayPdf } = await import("./overlayPdf");
    const task = openOverlayPdf(bytes);
    try {
      const pdf = await task.promise;
      return { file, pdf, pageCount: pdf.numPages, dispose: () => void task.destroy().catch(() => {}) };
    } catch {
      await task.destroy().catch(() => {});
      throw new Error(`无法读取 ${file.name}，请检查文件是否损坏或受密码保护。`);
    }
  }
  const jpeg = bytes[0] === 0xff && bytes[1] === 0xd8;
  const png = bytes[0] === 0x89 && new TextDecoder().decode(bytes.subarray(1, 4)) === "PNG";
  if (overprint || !(jpeg || png)) throw new Error(overprint ? "原卷套印只接受一份批阅痕迹 PDF。" : "请选择有效的 PDF、JPG 或 PNG 文件。");
  const image = await createImageBitmap(file);
  return { file, image, pageCount: 1, dispose: () => image.close() };
}

export async function composePrintDocument(sources: PrintSource[], options: {
  widthMm: number;
  heightMm: number;
  range: string;
  perSheet: PagesPerSheet;
  landscape: boolean;
  fit: boolean;
  overprint: boolean;
}, signal: AbortSignal): Promise<File> {
  const width = options.widthMm * 72 / 25.4;
  const height = options.heightMm * 72 / 25.4;
  if (options.overprint) {
    const source = sources[0]!;
    for (let number = 1; number <= source.pageCount; number++) {
      signal.throwIfAborted();
      const page = await source.pdf!.getPage(number);
      const size = page.getViewport({ scale: 1 });
      if (Math.abs(size.width - width) > 0.5 * 72 / 25.4 || Math.abs(size.height - height) > 0.5 * 72 / 25.4) {
        throw new Error(`第 ${number} 页尺寸与纸张不一致，请核对原卷纸型。`);
      }
    }
    return source.file.type === "application/pdf" ? source.file : new File([source.file], source.file.name, { type: "application/pdf" });
  }

  const { PDFDocument } = await import("pdf-lib");
  const output = await PDFDocument.create();
  const ordered = sources.flatMap(source => Array.from({ length: source.pageCount }, (_, index) => ({ source, number: index + 1 })));
  const selected = selectPrintPages(options.range, ordered.length);
  const [columns, rows] = printGrids[options.perSheet];
  const pixelsPerPoint = Math.min(150 / 72, 2500 / Math.max(width, height));
  const sheet = document.createElement("canvas");
  sheet.width = Math.max(1, Math.round(width * pixelsPerPoint));
  sheet.height = Math.max(1, Math.round(height * pixelsPerPoint));
  const ctx = sheet.getContext("2d", { alpha: false })!;
  const cellW = sheet.width / columns;
  const cellH = sheet.height / rows;

  for (let start = 0; start < selected.length; start += options.perSheet) {
    signal.throwIfAborted();
    ctx.fillStyle = "white";
    ctx.fillRect(0, 0, sheet.width, sheet.height);
    for (const [slot, index] of selected.slice(start, start + options.perSheet).entries()) {
      signal.throwIfAborted();
      const { source, number } = ordered[index]!;
      const page = await source.pdf?.getPage(number);
      const size = page?.getViewport({ scale: 1 });
      const sourceW = size?.width ?? source.image!.width * 72 / 96;
      const sourceH = size?.height ?? source.image!.height * 72 / 96;
      const boxW = options.landscape ? cellH : cellW;
      const boxH = options.landscape ? cellW : cellH;
      const scale = options.fit || options.perSheet > 1 ? Math.min(boxW / sourceW, boxH / sourceH) : pixelsPerPoint;
      let bitmap: CanvasImageSource | undefined = source.image;
      if (page) {
        const canvas = document.createElement("canvas");
        const viewport = page.getViewport({ scale: Math.min(scale, 2500 / Math.max(sourceW, sourceH)) });
        canvas.width = Math.ceil(viewport.width);
        canvas.height = Math.ceil(viewport.height);
        const task = page.render({ canvas, viewport });
        const cancel = () => task.cancel();
        signal.throwIfAborted();
        signal.addEventListener("abort", cancel, { once: true });
        try { await task.promise; } finally { signal.removeEventListener("abort", cancel); }
        bitmap = canvas;
      }
      const x = slot % columns * cellW;
      const y = Math.floor(slot / columns) * cellH;
      ctx.save();
      ctx.beginPath();
      ctx.rect(x, y, cellW, cellH);
      ctx.clip();
      ctx.translate(x + cellW / 2, y + cellH / 2);
      if (options.landscape) ctx.rotate(Math.PI / 2);
      ctx.drawImage(bitmap!, -sourceW * scale / 2, -sourceH * scale / 2, sourceW * scale, sourceH * scale);
      ctx.restore();
    }
    const jpeg = await new Promise<Blob>((resolve, reject) => {
      sheet.toBlob(blob => blob ? resolve(blob) : reject(new Error("无法生成打印页。")), "image/jpeg", 0.85);
    });
    const image = await output.embedJpg(await jpeg.arrayBuffer());
    output.addPage([width, height]).drawImage(image, { x: 0, y: 0, width, height });
  }
  const bytes = new Uint8Array(await output.save());
  if (bytes.length > PDF_MAX_BYTES) throw new Error("生成的 PDF 超过 10 MB，请减少页数或分批打印。");
  const name = sources.length === 1 ? sources[0]!.file.name.replace(/\.[^.]+$/, "") : `${sources[0]!.file.name.replace(/\.[^.]+$/, "")} 等 ${sources.length} 个文件`;
  return new File([bytes], `${name}.pdf`, { type: "application/pdf" });
}
