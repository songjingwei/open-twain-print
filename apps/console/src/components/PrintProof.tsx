import { createEffect, createSignal, onCleanup, Show, type Component } from "solid-js";
import type { PDFDocumentProxy, PDFDocumentLoadingTask } from "pdfjs-dist";

export const PrintProof: Component<{ file: File; offsetX: number; offsetY: number }> = (props) => {
  const [document, setDocument] = createSignal<PDFDocumentProxy>();
  const [index, setIndex] = createSignal(1);
  const [zoom, setZoom] = createSignal(1);
  const [error, setError] = createSignal("");
  const [ready, setReady] = createSignal(false);
  let canvas!: HTMLCanvasElement;

  createEffect(() => {
    const file = props.file;
    let closed = false;
    let task: PDFDocumentLoadingTask | undefined;
    setDocument(undefined);
    setIndex(1);
    setError("");
    setReady(false);
    void (async () => {
      const [{ openOverlayPdf }, bytes] = await Promise.all([import("../lib/overlayPdf"), file.arrayBuffer()]);
      if (closed) return;
      task = openOverlayPdf(new Uint8Array(bytes));
      const pdf = await task.promise;
      if (!closed) setDocument(pdf);
    })().catch(() => { if (!closed) setError("无法打开打印预览。"); });
    onCleanup(() => { closed = true; void task?.destroy().catch(() => {}); });
  });

  createEffect(() => {
    const pdf = document();
    const pageNumber = index();
    const offsetX = props.offsetX;
    const offsetY = props.offsetY;
    if (!pdf) return;
    let closed = false;
    let cancel: (() => void) | undefined;
    setReady(false);
    setError("");
    void (async () => {
      const page = await pdf.getPage(pageNumber);
      if (closed) return;
      const size = page.getViewport({ scale: 1 });
      const scale = Math.min(2, 1600 / Math.max(size.width, size.height));
      const viewport = page.getViewport({ scale });
      const target = window.document.createElement("canvas");
      target.width = Math.ceil(viewport.width);
      target.height = Math.ceil(viewport.height);
      const task = page.render({ canvas: target, viewport, transform: [1, 0, 0, 1, offsetX * 72 / 25.4 * scale, offsetY * 72 / 25.4 * scale] });
      cancel = () => task.cancel();
      await task.promise;
      if (closed) return;
      canvas.width = target.width;
      canvas.height = target.height;
      canvas.getContext("2d")!.drawImage(target, 0, 0);
      setReady(true);
    })().catch(() => { if (!closed) setError("无法渲染此页。"); });
    onCleanup(() => { closed = true; cancel?.(); });
  });

  return (
    <div class="pp-proof">
      <div class="pp-proofScroll" classList={{ "pp-proofScroll--zoom": zoom() > 1 }}>
        <canvas ref={canvas} hidden={!ready()} aria-label={`打印预览第 ${index()} 页`} style={{ "--preview-zoom": zoom() }} />
        <Show when={!ready()}><p class={error() ? "pp-warn" : "pp-loading"} role={error() ? "alert" : "status"}>{error() || "正在渲染预览…"}</p></Show>
      </div>
      <Show when={document()}>{pdf => (
        <div class="pp-proofTools" role="group" aria-label="打印预览操作">
          <button type="button" class="pp-icon-btn" disabled={index() === 1} onClick={() => setIndex(value => value - 1)} aria-label="上一张">‹</button>
          <span class="pp-page-label" aria-live="polite">{index()} / {pdf().numPages}</span>
          <button type="button" class="pp-icon-btn" disabled={index() >= pdf().numPages} onClick={() => setIndex(value => value + 1)} aria-label="下一张">›</button>
          <div class="pp-proofZoom">
            <button type="button" class="pp-text-btn" disabled={zoom() === 1} onClick={() => setZoom(value => Math.max(1, value - 0.25))} aria-label="缩小">−</button>
            <button type="button" class="pp-text-btn" onClick={() => setZoom(1)}>{zoom() === 1 ? "适合窗口" : `${zoom() * 100}%`}</button>
            <button type="button" class="pp-text-btn" disabled={zoom() >= 2} onClick={() => setZoom(value => value + 0.25)} aria-label="放大">+</button>
          </div>
        </div>
      )}</Show>
    </div>
  );
};
