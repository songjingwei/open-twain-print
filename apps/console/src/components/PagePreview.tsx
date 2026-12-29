import {
  createEffect,
  createMemo,
  createSignal,
  onCleanup,
  Show,
  type Component,
} from "solid-js";
import type { PrintOffsetMm } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { OverlayPreview } from "./OverlayPreview";
import "./preview.css";

export interface PagePreviewProps {
  c: ConsoleStore;
  mode: "scan" | "print";
  pdf: File | null;
  offsetMm: PrintOffsetMm;
  media?: import("@open-twain-print/sdk").PrintMediaSize;
  /** Office home: no overlay; scan save/export. Defaults to debug-console overlay. */
  office?: boolean;
}

function IconChevronLeft() {
  return (
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true">
      <path
        d="M14.5 6.5L9 12l5.5 5.5"
        stroke="currentColor"
        stroke-width="1.8"
        stroke-linecap="round"
        stroke-linejoin="round"
      />
    </svg>
  );
}

function IconChevronRight() {
  return (
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true">
      <path
        d="M9.5 6.5L15 12l-5.5 5.5"
        stroke="currentColor"
        stroke-width="1.8"
        stroke-linecap="round"
        stroke-linejoin="round"
      />
    </svg>
  );
}

function IconExpand() {
  return (
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true">
      <path
        d="M9 3H5a2 2 0 00-2 2v4M15 3h4a2 2 0 012 2v4M9 21H5a2 2 0 01-2-2v-4M15 21h4a2 2 0 002-2v-4"
        stroke="currentColor"
        stroke-width="1.8"
        stroke-linecap="round"
        stroke-linejoin="round"
      />
    </svg>
  );
}

function IconDownload() {
  return (
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" aria-hidden="true">
      <path
        d="M12 4v10M8.5 10.5L12 14l3.5-3.5M5 18h14"
        stroke="currentColor"
        stroke-width="1.8"
        stroke-linecap="round"
        stroke-linejoin="round"
      />
    </svg>
  );
}

/** 扫描空白态：微倾纸叠、L 形取景框、扫描光带 */
function ScanEmptyArt() {
  return (
    <svg
      class="pp-art"
      width="180"
      height="145"
      viewBox="0 0 180 145"
      fill="none"
      aria-hidden="true"
    >
      <ellipse cx="90" cy="132" rx="50" ry="5" fill="#233454" opacity="0.05" />
      <g transform="translate(90 72) rotate(-7)">
        <rect x="-46" y="-38" width="80" height="104" rx="5" fill="#f7f9fc" stroke="#dce3ee" stroke-width="1.1" />
        <rect x="-40" y="-32" width="80" height="104" rx="5" fill="#fff" stroke="#d0d9e6" stroke-width="1.2" />
        <path d="M-28 -18h44M-28 -6h36M-28 6h40M-28 18h28" stroke="#c5d0e0" stroke-width="1.6" stroke-linecap="round" opacity="0.7" />
        <rect x="-18" y="2" width="26" height="18" rx="2.5" fill="#edf2f9" stroke="#c5d0e0" stroke-width="1" />
        <path d="M-12 16l6-8 5 5 8-11 6 9" stroke="#9aadc4" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round" />
      </g>
      <g stroke="#255ddd" stroke-width="2.2" stroke-linecap="round">
        <path d="M54 42h16M54 42v16" />
        <path d="M110 42h-16M110 42v16" />
        <path d="M54 102h16M54 102v-16" />
        <path d="M110 102h-16M110 102v-16" />
      </g>
      <rect x="34" y="68" width="112" height="12" rx="6" fill="url(#ppScanGlow)" opacity="0.45" />
      <rect x="42" y="73" width="96" height="2" rx="1" fill="#3d7aff" opacity="0.85" />
      <defs>
        <linearGradient id="ppScanGlow" x1="90" y1="68" x2="90" y2="80" gradientUnits="userSpaceOnUse">
          <stop stop-color="#255ddd" stop-opacity="0" />
          <stop offset="0.45" stop-color="#5b8fff" stop-opacity="0.55" />
          <stop offset="1" stop-color="#255ddd" stop-opacity="0" />
        </linearGradient>
      </defs>
    </svg>
  );
}

/** 打印空白态：文档轮廓与页角 */
function PrintEmptyArt() {
  return (
    <svg
      class="pp-art"
      width="180"
      height="145"
      viewBox="0 0 180 145"
      fill="none"
      aria-hidden="true"
    >
      <ellipse cx="90" cy="128" rx="48" ry="6" fill="#233454" opacity="0.06" />
      <rect x="52" y="28" width="76" height="92" rx="6" fill="#fff" stroke="#d4dce8" stroke-width="1.2" />
      <path d="M52 40h76" stroke="#e0e6ef" stroke-width="1" />
      <path
        d="M64 52h52M64 64h44M64 76h40M64 88h48"
        stroke="#b8c6d8"
        stroke-width="2"
        stroke-linecap="round"
      />
      <rect x="64" y="98" width="28" height="10" rx="2" fill="#edf3ff" stroke="#255ddd" stroke-width="1" opacity="0.9" />
      <path
        d="M118 36l14 14"
        stroke="#255ddd"
        stroke-width="1.5"
        stroke-linecap="round"
        opacity="0.4"
      />
      <path
        d="M70 118h40"
        stroke="#255ddd"
        stroke-width="2"
        stroke-linecap="round"
        opacity="0.25"
      />
      <text
        x="90"
        y="76"
        text-anchor="middle"
        fill="#65758c"
        font-size="11"
        font-family="system-ui, sans-serif"
        opacity="0.55"
      >
        PDF
      </text>
    </svg>
  );
}

function exportErrorMessage(error: unknown): string {
  if (error instanceof Error && error.message) return error.message;
  return "合并扫描页失败，请稍后重试。";
}

export const PagePreview: Component<PagePreviewProps> = (props) => {
  const office = () => props.office === true;
  const [pageIndex, setPageIndex] = createSignal(0);
  const [pdfUrl, setPdfUrl] = createSignal<string | null>(null);
  const [pdfRejected, setPdfRejected] = createSignal(false);
  const [preferOverlay, setPreferOverlay] = createSignal(true);
  const [exportBusy, setExportBusy] = createSignal(false);
  const [exportError, setExportError] = createSignal<string | null>(null);
  let exportGen = 0;

  const overlayCandidate = () => {
    if (office() || props.mode !== "print" || !props.c.selectedScanJobId()) return null;
    return props.pdf?.type === "application/pdf" ? props.pdf : null;
  };
  const overlayFile = () => preferOverlay() ? overlayCandidate() : null;
  const selectedJob = () => props.c.scanJobs().find((job) => job.jobId === props.c.selectedScanJobId());

  const sortedPages = createMemo(() =>
    [...props.c.pages()].sort((a, b) => a.sequence - b.sequence),
  );

  const totalPages = () => sortedPages().length;
  const currentPage = () => sortedPages()[pageIndex()] ?? null;
  const currentUrl = () => {
    const p = currentPage();
    return p ? props.c.previewUrls()[p.pageId] : undefined;
  };

  const pagesIncomplete = () => {
    const job = selectedJob();
    if (!job) return totalPages() === 0;
    const urls = props.c.previewUrls();
    const listed = sortedPages();
    if (listed.length < job.pageCount) return true;
    return listed.some((p) => !urls[p.pageId]);
  };

  const canMergePdf = () =>
    office() &&
    props.mode === "scan" &&
    totalPages() > 0 &&
    !pagesIncomplete() &&
    selectedJob()?.status === "completed" &&
    !exportBusy();

  createEffect(() => {
    props.c.selectedScanJobId();
    setPageIndex(0);
    exportGen += 1;
    setExportBusy(false);
    setExportError(null);
  });

  createEffect(() => {
    const n = sortedPages().length;
    setPageIndex((i) => (n === 0 ? 0 : Math.min(i, n - 1)));
  });

  createEffect(() => {
    const mode = props.mode;
    const file = props.pdf;
    let objectUrl: string | null = null;

    if (mode !== "print" || overlayFile()) {
      setPdfRejected(false);
      setPdfUrl(null);
      return;
    }

    if (!file) {
      setPdfRejected(false);
      setPdfUrl(null);
      return;
    }

    if (file.type !== "application/pdf") {
      setPdfRejected(true);
      setPdfUrl(null);
      return;
    }

    setPdfRejected(false);
    const blob = file.slice(0, file.size, "application/pdf");
    objectUrl = URL.createObjectURL(blob);
    setPdfUrl(objectUrl);

    onCleanup(() => {
      if (objectUrl) {
        URL.revokeObjectURL(objectUrl);
      }
    });
  });

  const pdfObjectData = () => {
    const base = pdfUrl();
    return base ? `${base}#toolbar=0&view=Fit` : null;
  };

  const downloadOriginalPdf = () => {
    const url = pdfUrl();
    const file = props.pdf;
    if (!url || !file || file.type !== "application/pdf") return;
    const a = document.createElement("a");
    a.href = url;
    a.download = file.name || "document.pdf";
    a.rel = "noopener";
    a.click();
  };

  const title = () => {
    if (props.mode === "scan") return "扫描预览";
    if (overlayFile()) return "套印叠加预览";
    return pdfUrl() ? "普通 PDF 预览" : "打印预览";
  };

  const goPrev = () => setPageIndex((i) => Math.max(0, i - 1));
  const goNext = () =>
    setPageIndex((i) => Math.min(totalPages() - 1, i + 1));

  const openOriginal = () => {
    const url = currentUrl();
    if (url) window.open(url, "_blank", "noopener,noreferrer");
  };

  const downloadPage = () => {
    const url = currentUrl();
    const p = currentPage();
    if (!url || !p) return;
    const a = document.createElement("a");
    a.href = url;
    a.download = office()
      ? `扫描第${p.sequence}页.jpg`
      : `${p.pageId}.jpg`;
    a.rel = "noopener";
    a.click();
  };

  const downloadMergedPdf = () => {
    if (!canMergePdf()) return;
    const gen = ++exportGen;
    const jobId = props.c.selectedScanJobId();
    const pages = sortedPages();
    const urls = { ...props.c.previewUrls() };
    setExportError(null);
    setExportBusy(true);
    void (async () => {
      try {
        const { bytesFromUrl, mergeScanPagesToPdf, downloadBlob } = await import("../lib/scanExport");
        if (gen !== exportGen) return;
        const buffers: Uint8Array[] = [];
        for (const page of pages) {
          const url = urls[page.pageId];
          if (!url) throw new Error("扫描页尚未全部就绪，无法合并 PDF。");
          buffers.push(await bytesFromUrl(url));
          if (gen !== exportGen) return;
        }
        const pdfBytes = await mergeScanPagesToPdf(buffers);
        if (gen !== exportGen) return;
        const copy = new Uint8Array(pdfBytes.byteLength);
        copy.set(pdfBytes);
        downloadBlob(
          new Blob([copy], { type: "application/pdf" }),
          `${jobId ?? "scan"}.pdf`,
        );
      } catch (error) {
        if (gen === exportGen) setExportError(exportErrorMessage(error));
      } finally {
        if (gen === exportGen) setExportBusy(false);
      }
    })();
  };

  const scanStatus = () => {
    if (props.mode !== "scan" || !office()) return null;
    const job = selectedJob();
    if (exportBusy()) return { kind: "busy" as const, text: "正在生成多页 PDF…" };
    if (job?.status === "failed") {
      return { kind: "error" as const, text: "扫描失败。已出的页仍可保存为 JPG，但无法按顺序合并全部页。" };
    }
    if (job?.status === "cancelled") {
      return { kind: "error" as const, text: "扫描已取消。已出的页仍可保存为 JPG。" };
    }
    if (exportError()) return { kind: "error" as const, text: exportError()! };
    if (!job && totalPages() === 0) return null;
    if (pagesIncomplete()) {
      const expected = job?.pageCount ?? totalPages();
      const ready = sortedPages().filter((p) => props.c.previewUrls()[p.pageId]).length;
      if (props.c.busy() === "pages" || job?.status === "running" || job?.status === "accepted") {
        return {
          kind: "busy" as const,
          text: `扫描页尚未齐（${ready}/${expected}），生成完成后可合并下载 PDF。`,
        };
      }
      return {
        kind: "warn" as const,
        text: `扫描页尚未齐（${ready}/${expected}），请稍候或重新选择任务。`,
      };
    }
    return null;
  };

  return (
    <section class="pp-card" classList={{ "pp-card--office": office() }} aria-labelledby="pp-heading">
      <header class="pp-head">
        <h2 id="pp-heading" class="pp-title">
          {title()}
        </h2>
        <Show when={props.mode === "scan" && totalPages() > 0}>
          <div class="pp-toolbar" role="toolbar" aria-label="扫描页导航">
            <button
              type="button"
              class="pp-icon-btn"
              disabled={pageIndex() <= 0}
              onClick={goPrev}
              aria-label="上一页"
            >
              <IconChevronLeft />
            </button>
            <span class="pp-page-label" aria-live="polite">
              {pageIndex() + 1} / {totalPages()}
            </span>
            <button
              type="button"
              class="pp-icon-btn"
              disabled={pageIndex() >= totalPages() - 1}
              onClick={goNext}
              aria-label="下一页"
            >
              <IconChevronRight />
            </button>
            <Show when={!office()}>
              <button
                type="button"
                class="pp-icon-btn"
                disabled={!currentUrl()}
                onClick={openOriginal}
                aria-label="扩展查看原图"
                title="扩展查看原图"
              >
                <IconExpand />
              </button>
              <button
                type="button"
                class="pp-icon-btn"
                disabled={!currentUrl()}
                onClick={downloadPage}
                aria-label="下载当前页"
                title="下载"
              >
                <IconDownload />
              </button>
            </Show>
            <Show when={office()}>
              <button
                type="button"
                class="pp-text-btn"
                disabled={!currentUrl()}
                onClick={downloadPage}
                aria-label="保存当前 JPG"
              >
                保存当前 JPG
              </button>
              <button
                type="button"
                class="pp-text-btn"
                disabled={!canMergePdf()}
                onClick={downloadMergedPdf}
                aria-label="按顺序合并全部扫描页下载多页 PDF"
              >
                {exportBusy() ? "生成中…" : "下载多页 PDF"}
              </button>
            </Show>
          </div>
        </Show>
        <Show when={overlayCandidate()}>
          <button type="button" class="pp-fallback-dl pp-view-toggle"
            onClick={() => setPreferOverlay((value) => !value)}>
            {overlayFile() ? "普通 PDF 预览" : "叠加预览"}
          </button>
        </Show>
      </header>

      <Show when={scanStatus()}>
        {(status) => (
          <p
            class={`pp-overlay-status ${status().kind === "error" ? "pp-warn" : status().kind === "warn" ? "pp-warn" : "pp-loading"}`}
            role={status().kind === "error" || status().kind === "warn" ? "alert" : "status"}
            aria-live="polite"
          >
            {status().text}
          </p>
        )}
      </Show>

      <Show when={!office() && pdfUrl() && !props.c.selectedScanJobId()}>
        <p class="pp-overlay-status pp-loading">在任务记录中查看扫描原卷，再返回打印即可叠加预览。</p>
      </Show>
      <Show when={!overlayFile()}>
      <div class="pp-body">
        <div class="pp-canvas">
          <Show
            when={props.mode === "scan"}
            fallback={
              <Show
                when={pdfRejected()}
                fallback={
                  <Show
                    when={pdfUrl()}
                    fallback={
                      <div class="pp-layer">
                        <div class="pp-empty">
                          <PrintEmptyArt />
                          <p class="pp-empty-title">等待选择 PDF</p>
                          <p class="pp-empty-hint">
                            选择 PDF 后，可在这里预览文件。
                          </p>
                        </div>
                      </div>
                    }
                  >
                    {(url) => (
                      <div class="pp-layer">
                        <object
                          class="pp-pdf-object"
                          type="application/pdf"
                          data={pdfObjectData() ?? url()}
                          aria-label="PDF 打印预览"
                        >
                          <div class="pp-pdf-fallback">
                            <p>当前浏览器无法内嵌预览 PDF。</p>
                            <button
                              type="button"
                              class="pp-fallback-dl"
                              onClick={downloadOriginalPdf}
                            >
                              下载原文件
                            </button>
                          </div>
                        </object>
                      </div>
                    )}
                  </Show>
                }
              >
                <div class="pp-layer">
                  <p class="pp-warn" role="alert">
                    仅支持 application/pdf 类型的文件，请重新选择。
                  </p>
                </div>
              </Show>
            }
          >
            <Show
              when={totalPages() > 0}
              fallback={
                <Show
                  when={
                    props.c.busy() === "pages" && props.c.selectedScanJobId()
                  }
                  fallback={
                    <div class="pp-layer">
                      <div class="pp-empty">
                        <ScanEmptyArt />
                        <p class="pp-empty-title">等待扫描</p>
                        <p class="pp-empty-hint">
                          扫描后可在这里逐页查看图像
                        </p>
                      </div>
                    </div>
                  }
                >
                  <div class="pp-layer">
                    <p class="pp-loading" aria-live="polite">
                      正在加载页面…
                    </p>
                  </div>
                </Show>
              }
            >
              <Show
                when={currentUrl()}
                fallback={
                  <div class="pp-layer">
                    <p class="pp-loading" aria-live="polite">
                      正在加载页面…
                    </p>
                  </div>
                }
              >
              {(url) => (
                <div class="pp-layer">
                  <img
                    class="pp-image"
                    src={url()}
                    alt={
                      currentPage()
                        ? `扫描第 ${currentPage()!.sequence} 页`
                        : "扫描预览"
                    }
                  />
                </div>
              )}
              </Show>
            </Show>
          </Show>
        </div>
      </div>
      </Show>
      <Show keyed when={overlayFile()}>
        {(file) => (
          <OverlayPreview file={file} jobId={props.c.selectedScanJobId()} job={selectedJob()}
            pages={sortedPages()} previewUrls={props.c.previewUrls()} pagesLoading={props.c.busy() === "pages"}
            offsetMm={props.offsetMm} media={props.media} />
        )}
      </Show>
    </section>
  );
};
