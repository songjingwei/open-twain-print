import {
  createEffect,
  createMemo,
  createSignal,
  For,
  onCleanup,
  Show,
  type Component,
} from "solid-js";
import type { PrintOffsetMm } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { OverlayPreview } from "./OverlayPreview";
import { PrintProof } from "./PrintProof";
import { apiErrorLabel } from "../lib/errors";
import "./preview.css";

export interface PagePreviewProps {
  c: ConsoleStore;
  mode: "scan" | "print";
  pdf: File | null;
  offsetMm: PrintOffsetMm;
  media?: import("@open-twain-print/sdk").PrintMediaSize;
  office?: boolean;
  overprint?: boolean;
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
  const [exportBusy, setExportBusy] = createSignal<false | "image" | "pdf">(false);
  const [exportError, setExportError] = createSignal<string | null>(null);
  const [imageZoom, setImageZoom] = createSignal(1);
  const [rotations, setRotations] = createSignal<Record<string, number>>({});
  const [expanded, setExpanded] = createSignal(false);
  let exportGen = 0;

  const overlayCandidate = () => {
    if ((office() && !props.overprint) || props.mode !== "print" || !props.c.selectedScanJobId()) return null;
    return props.pdf?.type === "application/pdf" ? props.pdf : null;
  };
  const overlayFile = () => preferOverlay() ? overlayCandidate() : null;
  const selectedJob = () => props.c.scanJobs().find((job) => job.jobId === props.c.selectedScanJobId());

  const sortedPages = createMemo(() =>
    [...props.c.pages()].sort((a, b) => a.sequence - b.sequence),
  );

  const totalPages = () => sortedPages().length;
  const currentPage = () => sortedPages()[pageIndex()] ?? null;
  const rotation = () => rotations()[currentPage()?.pageId ?? ""] ?? 0;
  const rotate = () => {
    const page = currentPage();
    if (page) setRotations(previous => ({ ...previous, [page.pageId]: ((previous[page.pageId] ?? 0) + 90) % 360 }));
  };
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
    setImageZoom(1);
    setRotations({});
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
    return !office() && pdfUrl() ? "普通 PDF 预览" : "打印预览";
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
    if (office() && rotation()) {
      void downloadImage("jpg");
      return;
    }
    const a = document.createElement("a");
    a.href = url;
    a.download = office()
      ? `扫描第${p.sequence}页.jpg`
      : `${p.pageId}.jpg`;
    a.rel = "noopener";
    a.click();
  };

  const downloadImage = async (format: "jpg" | "png") => {
    const url = currentUrl();
    const page = currentPage();
    if (!url || !page || exportBusy()) return;
    const angle = rotation();
    const gen = ++exportGen;
    setExportError(null);
    setExportBusy("image");
    try {
      const { downloadBlob, encodeScanImage } = await import("../lib/scanExport");
      const response = await fetch(url);
      if (!response.ok) throw new Error("无法读取扫描页。");
      const image = await encodeScanImage(await response.blob(), angle, format === "png" ? "image/png" : "image/jpeg");
      if (gen === exportGen) downloadBlob(image, `扫描第${page.sequence}页.${format}`);
    } catch (error) {
      if (gen === exportGen) setExportError(error instanceof Error ? error.message : "无法保存扫描图像。");
    } finally {
      if (gen === exportGen) setExportBusy(false);
    }
  };

  const downloadMergedPdf = () => {
    if (!canMergePdf()) return;
    const gen = ++exportGen;
    const jobId = props.c.selectedScanJobId();
    const pages = sortedPages();
    const urls = { ...props.c.previewUrls() };
    const angles = rotations();
    setExportError(null);
    setExportBusy("pdf");
    void (async () => {
      try {
        const { bytesFromUrl, mergeScanPagesToPdf, downloadBlob, encodeScanImage } = await import("../lib/scanExport");
        if (gen !== exportGen) return;
        const buffers: Uint8Array[] = [];
        for (const page of pages) {
          const url = urls[page.pageId];
          if (!url) throw new Error("扫描页尚未全部就绪，无法合并 PDF。");
          const bytes = await bytesFromUrl(url);
          if (gen !== exportGen) return;
          const angle = angles[page.pageId];
          if (angle) {
            const image = await encodeScanImage(new Blob([new Uint8Array(bytes)]), angle, "image/jpeg");
            buffers.push(new Uint8Array(await image.arrayBuffer()));
          } else {
            buffers.push(bytes);
          }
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
    if (exportBusy()) return { kind: "busy" as const, text: exportBusy() === "image" ? "正在生成扫描图像…" : "正在生成多页 PDF…" };
    if (job?.status === "failed") {
      const reason = job.errorCode === "device.outOfPaper"
        ? "设备报告缺纸。使用单面或双面进纸时，请将纸放入自动进纸器。如果纸放在玻璃上，请改选「平板」。"
        : job.errorCode && apiErrorLabel(job.errorCode);
      return { kind: "error" as const, text: `${reason ? `扫描失败：${reason}` : "扫描失败，请检查设备后重试。"}${totalPages() > 0 ? "已扫出的页面仍可单独保存。" : ""}` };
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
    <section class="pp-card" classList={{ "pp-card--office": office(), "pp-card--expanded": expanded() }} aria-labelledby="pp-heading"
      onKeyDown={event => { if (event.key === "Escape" && expanded()) { event.preventDefault(); setExpanded(false); } }}>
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
            <span class="pp-page-label" aria-live="polite">{pageIndex() + 1} / {totalPages()}</span>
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
              <button type="button" class="pp-text-btn" disabled={!currentUrl() || !!exportBusy()} onClick={() => void downloadImage("png")}>保存 PNG</button>
              <button
                type="button"
                class="pp-text-btn"
                disabled={!canMergePdf()}
                onClick={downloadMergedPdf}
                aria-label="按顺序合并全部扫描页下载多页 PDF"
              >
                {exportBusy() === "pdf" ? "生成中…" : "下载多页 PDF"}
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
        <Show when={office() && (currentUrl() && props.mode === "scan" || props.mode === "print" && props.pdf)}>
          <button type="button" class="pp-icon-btn" aria-label={expanded() ? "退出全屏预览" : "全屏预览"}
            title={expanded() ? "退出全屏预览（Esc）" : "全屏预览"} onClick={() => setExpanded(value => !value)}><IconExpand /></button>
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
      <Show when={office() && props.mode === "print" && props.pdf && !overlayFile() ? props.pdf : null}>
        {file => <PrintProof file={file()} offsetX={props.offsetMm.x} offsetY={props.offsetMm.y} />}
      </Show>
      <Show when={!overlayFile() && !(office() && props.mode === "print" && props.pdf)}>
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
                          <p class="pp-empty-title">尚无打印预览</p>
                          <p class="pp-empty-hint">{office() ? "添加文件后即可查看打印版面。" : "选择 PDF 后即可预览。"}</p>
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
                        <p class="pp-empty-title">{office() && selectedJob()?.status === "failed" ? "未收到扫描页" : "等待扫描"}</p>
                        <Show when={!office() || selectedJob()?.status !== "failed"}>
                          <p class="pp-empty-hint">扫描后可在这里逐页查看图像</p>
                        </Show>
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
                <div class="pp-layer" classList={{ "pp-scanZoom": office() && imageZoom() > 1 }}>
                  <img
                    class="pp-image"
                    style={office() ? { transform: `rotate(${rotation()}deg)`, ...(imageZoom() > 1 ? { width: `${imageZoom() * 100}%`, "max-width": "none", "max-height": "none" } : rotation() % 180 ? { "max-width": "75%", "max-height": "75%" } : {}) } : undefined}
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
      <Show when={office() && props.mode === "scan" && totalPages() > 1}>
        <div class="pp-thumbnails" role="group" aria-label="扫描页缩略图">
          <For each={sortedPages()}>{(page, index) => (
            <button type="button" aria-label={`查看扫描第 ${page.sequence} 页`} aria-pressed={pageIndex() === index()}
              onClick={() => setPageIndex(index())}>
              <Show when={props.c.previewUrls()[page.pageId]}>{url => <img loading="lazy" src={url()} alt="" />}</Show>
              <span>{page.sequence}</span>
            </button>
          )}</For>
        </div>
      </Show>
      <Show when={office() && props.mode === "scan" && currentUrl()}>
        <div class="pp-proofTools" role="group" aria-label="扫描预览缩放">
          <button type="button" class="pp-text-btn" disabled={imageZoom() === 1} onClick={() => setImageZoom(value => Math.max(1, value - 0.25))} aria-label="缩小扫描页">−</button>
          <button type="button" class="pp-text-btn" onClick={() => setImageZoom(1)}>{imageZoom() === 1 ? "适合窗口" : `${imageZoom() * 100}%`}</button>
          <button type="button" class="pp-text-btn" disabled={imageZoom() >= 2} onClick={() => setImageZoom(value => value + 0.25)} aria-label="放大扫描页">+</button>
          <button type="button" class="pp-text-btn" onClick={rotate}>旋转页面</button>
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
