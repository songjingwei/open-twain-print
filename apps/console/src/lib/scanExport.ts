export type ScanImageKind = "jpg" | "png";

const JPG_ERR = "扫描页不是 JPEG 或 PNG，无法写入 PDF";
const READ_ERR = "无法读取扫描页图像";

/** ISO A4 portrait in PDF points (same as pdf-lib PageSizes.A4). */
export const A4_PORTRAIT_PT = { width: 595.28, height: 841.89 } as const;

/** Keep the blob URL long enough for Chromium/Edge to start the download. */
export const DOWNLOAD_REVOKE_MS = 2000;

export function scanImageKind(bytes: Uint8Array): ScanImageKind | null {
  if (bytes.length >= 3 && bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff) {
    return "jpg";
  }
  if (
    bytes.length >= 8 &&
    bytes[0] === 0x89 &&
    bytes[1] === 0x50 &&
    bytes[2] === 0x4e &&
    bytes[3] === 0x47 &&
    bytes[4] === 0x0d &&
    bytes[5] === 0x0a &&
    bytes[6] === 0x1a &&
    bytes[7] === 0x0a
  ) {
    return "png";
  }
  return null;
}

export async function bytesFromUrl(url: string): Promise<Uint8Array> {
  const res = await fetch(url);
  if (!res.ok) throw new Error(READ_ERR);
  return new Uint8Array(await res.arrayBuffer());
}

/** Scale the image to fit inside portrait A4, centered, without cropping. */
export function fitImageOnA4(imageWidth: number, imageHeight: number) {
  const { width: pageW, height: pageH } = A4_PORTRAIT_PT;
  if (!(imageWidth > 0) || !(imageHeight > 0)) {
    throw new Error("扫描页图像尺寸无效");
  }
  const scale = Math.min(pageW / imageWidth, pageH / imageHeight);
  const width = imageWidth * scale;
  const height = imageHeight * scale;
  return {
    x: (pageW - width) / 2,
    y: (pageH - height) / 2,
    width,
    height,
  };
}

/** Embed scan JPEGs (or PNG) on portrait A4 pages. Loads pdf-lib on demand. */
export async function mergeScanPagesToPdf(pages: Uint8Array[]): Promise<Uint8Array> {
  if (pages.length === 0) throw new Error("没有可导出的扫描页");
  const { PDFDocument, PageSizes } = await import("pdf-lib");
  const doc = await PDFDocument.create();
  for (const bytes of pages) {
    const kind = scanImageKind(bytes);
    if (!kind) throw new Error(JPG_ERR);
    const image = kind === "jpg" ? await doc.embedJpg(bytes) : await doc.embedPng(bytes);
    const page = doc.addPage(PageSizes.A4);
    page.drawImage(image, fitImageOnA4(image.width, image.height));
  }
  return doc.save();
}

export async function encodeScanImage(source: Blob, rotation: number, type: "image/png" | "image/jpeg"): Promise<Blob> {
  const image = await createImageBitmap(source);
  try {
    const canvas = document.createElement("canvas");
    const swap = rotation % 180 !== 0;
    canvas.width = swap ? image.height : image.width;
    canvas.height = swap ? image.width : image.height;
    const context = canvas.getContext("2d")!;
    if (type === "image/jpeg") {
      context.fillStyle = "white";
      context.fillRect(0, 0, canvas.width, canvas.height);
    }
    context.translate(canvas.width / 2, canvas.height / 2);
    context.rotate(rotation * Math.PI / 180);
    context.drawImage(image, -image.width / 2, -image.height / 2);
    return await new Promise((resolve, reject) => {
      canvas.toBlob(result => result ? resolve(result) : reject(new Error("无法生成扫描图像。")), type, 0.92);
    });
  } finally { image.close(); }
}

export function downloadBlob(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  a.rel = "noopener";
  a.click();
  window.setTimeout(() => URL.revokeObjectURL(url), DOWNLOAD_REVOKE_MS);
}
