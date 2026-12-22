export const PDF_MAX_BYTES = 10 * 1024 * 1024;

const PDF_MIME = "application/pdf";
const PDF_CHOOSE_MSG = "请选择 PDF 文件";
const PDF_MAGIC_MSG = "文件内容不是有效的 PDF（缺少 %PDF- 文件头）";

async function readPdfHead(file: Blob, n: number): Promise<Uint8Array> {
  const part = file.slice(0, n);
  if (typeof part.arrayBuffer === "function") {
    return new Uint8Array(await part.arrayBuffer());
  }
  return new Uint8Array(await new Response(part).arrayBuffer());
}

/** Quick checks before reading bytes. */
export function pdfPrecheck(file: File): string | null {
  if (file.size === 0) return "文件为空，无法作为 PDF 使用";
  if (file.size > PDF_MAX_BYTES) return "文件不能超过 10 MB";
  if (file.type !== PDF_MIME) return PDF_CHOOSE_MSG;
  return null;
}

export async function validatePdfFile(file: File): Promise<string | null> {
  const quick = pdfPrecheck(file);
  if (quick) return quick;
  try {
    const buf = await readPdfHead(file, 5);
    if (buf.length < 5) {
      return PDF_MAGIC_MSG;
    }
    const magic = new TextDecoder().decode(buf.subarray(0, 5));
    if (magic !== "%PDF-") {
      return PDF_MAGIC_MSG;
    }
  } catch {
    return "无法读取文件，请重试";
  }
  return null;
}
