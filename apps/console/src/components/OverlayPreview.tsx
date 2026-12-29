import { createEffect, createMemo, createSignal, onCleanup, Show, type Component } from "solid-js";
import type { Job, Page, PrintOffsetMm, PrintMediaSize } from "@open-twain-print/sdk";
import type { PDFDocumentProxy, PDFDocumentLoadingTask, PDFPageProxy, RenderTask } from "pdfjs-dist";
import { A4, layerOffset, layerSize, hasPaperAspectRatio, overlayPairingWarning } from "../lib/overlayGeometry";

const OverlaySheet: Component<{
  url: string;
  media: PrintMediaSize;
  sequence: number;
  canvas: HTMLCanvasElement | undefined;
  layerStyle: Record<string, string>;
  showMarks: boolean;
}> = (props) => {
  const [scanState, setScanState] = createSignal<"loading" | "ready" | "size" | "error">("loading");
  const [image, setImage] = createSignal<HTMLImageElement>();
  createEffect(() => {
    const loaded = image();
    if (loaded) setScanState(hasPaperAspectRatio(loaded.naturalWidth, loaded.naturalHeight, props.media) ? "ready" : "size");
  });
  const scanWarning = () => scanState() === "size" ? "扫描原卷比例与所选纸张不符，无法叠加此页。" : null;

  return (
    <>
      <div class="pp-overlay-paper" style={{"--paper-ratio": String(props.media.widthMm / props.media.heightMm)}}>
        <img
          class="pp-overlay-original"
          classList={{ "pp-overlay-original--a4": scanState() === "ready" }}
          src={props.url}
          alt={`扫描第 ${props.sequence} 页`}
          onLoad={event => setImage(event.currentTarget)}
          onError={() => setScanState("error")}
        />
        <Show when={scanState() === "ready" && props.showMarks && props.canvas}>
          <div class="pp-overlay-marks" style={props.layerStyle} aria-hidden="true">
            {props.canvas}
          </div>
        </Show>
      </div>
      <Show when={scanWarning()}>
        {(message) => <p class="pp-overlay-image-status pp-warn" role="alert">{message()}</p>}
      </Show>
      <Show when={scanState() === "error"}>
        <p class="pp-overlay-image-status pp-warn" role="alert">无法显示当前扫描原卷。</p>
      </Show>
    </>
  );
};

export const OverlayPreview: Component<{
  file: File;
  jobId: string | null;
  job: Job | undefined;
  pages: Page[];
  previewUrls: Record<string, string>;
  pagesLoading: boolean;
  offsetMm: PrintOffsetMm;
  media?: PrintMediaSize;
}> = (props) => {
  const [pdf, setPdf] = createSignal<PDFDocumentProxy>();
  const [loadError, setLoadError] = createSignal<string>();
  const [renderError, setRenderError] = createSignal<string>();
  const [rendered, setRendered] = createSignal<{ canvas: HTMLCanvasElement; size: NonNullable<ReturnType<typeof layerSize>> }>();
  const [pageIndex, setPageIndex] = createSignal(0);
  const [showMarks, setShowMarks] = createSignal(true);
  const [opacity, setOpacity] = createSignal(75);
  const page = () => props.pages[pageIndex()];
  const scanUrl = () => {
    const id = page()?.pageId;
    return id ? props.previewUrls[id] : undefined;
  };
  const warning = createMemo(() => {
    const document = pdf();
    return document ? overlayPairingWarning(props.job, props.pages, document.numPages) : null;
  });
  const pdfPageNumber = createMemo(() => !warning() && pdf() ? page()?.sequence : undefined);

  createEffect(() => {
    props.jobId;
    setPageIndex(0);
  });
  createEffect(() => {
    const count = props.pages.length;
    setPageIndex((i) => Math.max(0, Math.min(i, count - 1)));
  });

  createEffect(() => {
    const file = props.file;
    let disposed = false;
    let loadingTask: PDFDocumentLoadingTask | undefined;
    onCleanup(() => {
      disposed = true;
      void loadingTask?.destroy().catch(() => {});
    });

    void (async () => {
      try {
        const { openOverlayPdf } = await import("../lib/overlayPdf");
        if (disposed) return;
        const buffer = await file.arrayBuffer();
        if (disposed) return;
        loadingTask = openOverlayPdf(new Uint8Array(buffer));
        const doc = await loadingTask.promise;
        if (!disposed) setPdf(doc);
      } catch (error) {
        if (disposed) return;
        void loadingTask?.destroy().catch(() => {});
        loadingTask = undefined;
        setLoadError(error instanceof Error && error.name === "PasswordException"
          ? "此 PDF 受密码保护，无法叠加预览。"
          : "无法读取 PDF 以进行叠加预览，请尝试普通 PDF 预览。");
      }
    })();
  });

  createEffect(() => {
    const media = props.media;
    const documentProxy = pdf();
    const pageNumber = pdfPageNumber();
    setRendered(undefined);
    setRenderError(undefined);
    if (!documentProxy || pageNumber === undefined) return;

    let disposed = false;
    let pdfPage: PDFPageProxy | undefined;
    let canvas: HTMLCanvasElement | undefined;
    let task: RenderTask | undefined;
    onCleanup(() => {
      disposed = true;
      task?.cancel();
      pdfPage?.cleanup();
      if (canvas) canvas.width = canvas.height = 0;
    });

    void (async () => {
      try {
        const nextPage = await documentProxy.getPage(pageNumber);
        if (disposed) return;
        pdfPage = nextPage;
        const viewport = pdfPage.getViewport({ scale: 1 });
        const size = layerSize(viewport.width, viewport.height, media);
        if (!size) {
          setRenderError("此 PDF 页的尺寸与所选纸张不符，无法叠加此页。");
          return;
        }
        // Roughly 144 dpi with one raster in memory. CSS handles zoom, offsets and opacity.
        canvas = document.createElement("canvas");
        canvas.width = Math.ceil(viewport.width * 2);
        canvas.height = Math.ceil(viewport.height * 2);
        task = pdfPage.render({
          canvas,
          viewport,
          intent: "print",
          background: "rgba(0, 0, 0, 0)",
          transform: [canvas.width / viewport.width, 0, 0, canvas.height / viewport.height, 0, 0],
        });
        await task.promise;
        if (!disposed) setRendered({ canvas, size });
      } catch {
        if (!disposed) {
          if (canvas) canvas.width = canvas.height = 0;
          setRenderError("无法渲染此 PDF 页，请尝试普通 PDF 预览。");
        }
      }
    })();
  });

  const statusError = () => loadError() ?? warning() ?? renderError();
  const layerStyle = () => ({
    ...rendered()?.size,
    ...layerOffset(props.offsetMm, props.media),
    opacity: String(opacity() / 100),
  });

  return (
    <>
      <div class="pp-overlay-controls">
        <Show when={props.pages.length > 0}>
          <div class="pp-overlay-nav" role="group" aria-label="叠加页导航">
            <button type="button" class="pp-icon-btn" aria-label="上一页" disabled={pageIndex() <= 0}
              onClick={() => setPageIndex((i) => i - 1)}>‹</button>
            <span class="pp-page-label" aria-live="polite">{pageIndex() + 1} / {props.pages.length}</span>
            <button type="button" class="pp-icon-btn" aria-label="下一页" disabled={pageIndex() >= props.pages.length - 1}
              onClick={() => setPageIndex((i) => i + 1)}>›</button>
          </div>
        </Show>
        <label>
          <input type="checkbox" checked={showMarks()} onChange={(e) => setShowMarks(e.currentTarget.checked)} />
          显示批阅层
        </label>
        <label>
          批阅层透明度
          <input type="range" aria-label="批阅层透明度" min="0" max="100" step="5" value={100 - opacity()}
            disabled={!showMarks()} onInput={(e) => setOpacity(100 - Number(e.currentTarget.value))} />
          <span>{100 - opacity()}%</span>
        </label>
      </div>
      <Show when={statusError()} fallback={
        <Show when={!pdf() || (pdfPageNumber() !== undefined && !rendered())}>
          <p class="pp-overlay-status pp-loading" role="status">正在加载批阅 PDF…</p>
        </Show>
      }>
        {(message) => <p class="pp-overlay-status pp-warn" role="alert">{message()}</p>}
      </Show>
      <div class="pp-body">
        <div class="pp-canvas pp-overlay-canvas">
          <div class="pp-layer">
            <Show keyed when={scanUrl()} fallback={
              <p class="pp-loading" role="status">{props.pagesLoading ? "正在加载扫描原卷…" : "当前扫描原卷不可用。"}</p>
            }>
              {(url) => (
                <OverlaySheet media={props.media ?? A4} url={url} sequence={page()!.sequence} canvas={rendered()?.canvas}
                  layerStyle={layerStyle()} showMarks={showMarks()} />
              )}
            </Show>
          </div>
        </div>
      </div>
    </>
  );
};
