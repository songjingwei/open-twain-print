import { getDocument, GlobalWorkerOptions } from "pdfjs-dist";
import workerUrl from "pdfjs-dist/build/pdf.worker.min.mjs?url";

// Vite packages these resources as lazy modules with embedded bytes, including
// formats the Agent's static-file server may not recognize (e.g. .bcmap).
const resources = import.meta.glob<string>([
  "../../node_modules/pdfjs-dist/cmaps/*.bcmap",
  "../../node_modules/pdfjs-dist/standard_fonts/*.{pfb,ttf}",
  "../../node_modules/pdfjs-dist/wasm/{jbig2,openjpeg}.wasm",
], { query: "?url&inline", import: "default" });
const resourceDirs: Record<string, string> = {
  cMapUrl: "cmaps",
  standardFontDataUrl: "standard_fonts",
  wasmUrl: "wasm",
};

class LocalPdfResources {
  async fetch({ kind, filename }: { kind: string; filename: string }) {
    const load = resources[`../../node_modules/pdfjs-dist/${resourceDirs[kind]}/${filename}`];
    if (!load) throw new Error(`Missing bundled PDF resource: ${filename}`);
    const response = await fetch(await load());
    return new Uint8Array(await response.arrayBuffer());
  }
}

export function openOverlayPdf(data: Uint8Array) {
  GlobalWorkerOptions.workerSrc = workerUrl;
  return getDocument({
    data,
    BinaryDataFactory: LocalPdfResources,
    useWorkerFetch: false,
    stopAtErrors: true,
  });
}
