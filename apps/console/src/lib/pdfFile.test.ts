import { describe, expect, it } from "vitest";
import { pdfPrecheck, validatePdfFile } from "./pdfFile";

/** jsdom File.slice may not yield readable bytes; return a slice with arrayBuffer. */
function pdfTestFile(content: string, type = "application/pdf"): File {
  const bytes = new TextEncoder().encode(content);
  const file = new File([bytes], "test.pdf", { type });
  file.slice = (start = 0, end = bytes.length) => {
    const slice = bytes.subarray(start, end);
    return {
      arrayBuffer: async () => slice.buffer.slice(
        slice.byteOffset,
        slice.byteOffset + slice.byteLength,
      ),
    } as Blob;
  };
  return file;
}

describe("pdfPrecheck", () => {
  it("rejects non-pdf mime", () => {
    const f = new File(["x"], "a.txt", { type: "text/plain" });
    expect(pdfPrecheck(f)).toBe("请选择 PDF 文件");
  });

  it("rejects empty mime", () => {
    const f = new File(["x"], "a.pdf", { type: "" });
    expect(pdfPrecheck(f)).toBe("请选择 PDF 文件");
  });
});

describe("validatePdfFile", () => {
  it("accepts %PDF- header", async () => {
    const f = pdfTestFile("%PDF-1.4\n");
    expect(await validatePdfFile(f)).toBeNull();
  });

  it("rejects wrong magic", async () => {
    const f = pdfTestFile("NOTPD");
    expect(await validatePdfFile(f)).toMatch(/%PDF-/);
  });
});
