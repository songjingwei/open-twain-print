import { createEffect, createMemo, createSignal, For, on, onCleanup, Show, type Component } from "solid-js";
import type { PrintMediaSize } from "@open-twain-print/sdk";
import { composePrintDocument, loadPrintSource, selectPrintPages, type PrintSource } from "../lib/printDocument";
import type { PrintFormState } from "./PrintPanel";

export const PrintFiles: Component<{
  form: PrintFormState;
  media: PrintMediaSize;
  disabled: boolean;
  valid: boolean;
  onPdf: (file: File | null) => void;
  onChange: (patch: Partial<PrintFormState>) => void;
}> = (props) => {
  const [regularFiles, setRegularFiles] = createSignal<PrintSource[]>([]);
  const [overprintFiles, setOverprintFiles] = createSignal<PrintSource[]>([]);
  const sources = createMemo(() => props.form.overprint ? overprintFiles() : regularFiles());
  const mediaIsValid = createMemo(() => props.valid);
  const setSources = (files: PrintSource[]) => (props.form.overprint ? setOverprintFiles : setRegularFiles)(files);
  const [loading, setLoading] = createSignal(false);
  const [composing, setComposing] = createSignal(false);
  const [fileError, setFileError] = createSignal("");
  const [layoutError, setLayoutError] = createSignal("");
  const [drag, setDrag] = createSignal(false);
  let picker!: HTMLInputElement;
  let replaceFiles = false;
  let disposed = false;
  const busy = () => props.disabled || loading();
  const total = () => sources().reduce((count, source) => count + source.pageCount, 0);
  const selectedCount = () => {
    try { return selectPrintPages(props.form.pageRange ?? "", total()).length; } catch { return 0; }
  };

  onCleanup(() => {
    disposed = true;
    [...regularFiles(), ...overprintFiles()].forEach(source => source.dispose());
  });

  const composition = createMemo(() => {
    const overprint = props.form.overprint === true;
    return JSON.stringify({
      ...props.media,
      overprint,
      perSheet: overprint ? 1 : props.form.perSheet ?? 1,
      landscape: !overprint && props.form.landscape === true,
      range: overprint ? "" : props.form.pageRange ?? "",
      fit: !overprint && props.form.scaling !== "none",
    });
  });

  createEffect(on([sources, composition, loading, mediaIsValid], ([files, layout, reading, valid]) => {
    const options: Parameters<typeof composePrintDocument>[1] = JSON.parse(layout);
    props.onPdf(null);
    setLayoutError("");
    setComposing(false);
    if (reading || !files.length || !valid) return;
    if (options.overprint && (files.length !== 1 || !files[0]?.pdf)) {
      setLayoutError("请选择一份批阅痕迹 PDF 进行原卷套印。");
      return;
    }
    const abort = new AbortController();
    setComposing(true);
    const timer = window.setTimeout(() => {
      void composePrintDocument(files, options, abort.signal).then(pdf => {
        if (!abort.signal.aborted) props.onPdf(pdf);
      }).catch(error => {
        if (!abort.signal.aborted) setLayoutError(error instanceof Error ? error.message : "无法生成打印预览。");
      }).finally(() => {
        if (!abort.signal.aborted) setComposing(false);
      });
    }, 150);
    onCleanup(() => { window.clearTimeout(timer); abort.abort(); });
  }));

  async function add(files: File[], replace = false) {
    if (busy() || !files.length) return;
    const overprint = props.form.overprint === true;
    const previous = overprint || replace ? [] : regularFiles();
    if (overprint ? files.length !== 1 : files.length + previous.length > 20) {
      setFileError(overprint ? "请选择一份批阅痕迹 PDF。" : "最多添加 20 个文件。");
      return;
    }
    setFileError("");
    setLoading(true);
    const loaded: PrintSource[] = [];
    let count = previous.reduce((sum, source) => sum + source.pageCount, 0);
    try {
      for (const file of files) {
        const source = await loadPrintSource(file, overprint);
        loaded.push(source);
        if (disposed) return;
        count += source.pageCount;
        if (count > 50) throw new Error("合计不能超过 50 页。");
      }
      if (overprint) {
        overprintFiles().forEach(source => source.dispose());
        setOverprintFiles(loaded.splice(0));
      } else {
        if (replace) regularFiles().forEach(source => source.dispose());
        setRegularFiles([...previous, ...loaded.splice(0)]);
      }
      props.onChange({ ...(overprint ? {} : { pageRange: "" }), offsetX: 0, offsetY: 0 });
    } catch (error) {
      if (!disposed) setFileError(error instanceof Error ? error.message : "无法打开文件。");
    } finally {
      loaded.forEach(source => source.dispose());
      if (!disposed) setLoading(false);
    }
  }

  function move(index: number, target: number) {
    const ordered = [...sources()];
    [ordered[index], ordered[target]] = [ordered[target]!, ordered[index]!];
    setSources(ordered);
  }

  function clearFiles() {
    props.onPdf(null);
    sources().forEach(source => source.dispose());
    setSources([]);
    props.onChange({ ...(props.form.overprint ? {} : { pageRange: "" }), offsetX: 0, offsetY: 0 });
    setFileError("");
  }

  function remove(source: PrintSource) {
    props.onPdf(null);
    setSources(sources().filter(file => file !== source));
    source.dispose();
    props.onChange({ ...(props.form.overprint ? {} : { pageRange: "" }), offsetX: 0, offsetY: 0 });
    setFileError("");
  }

  return (
    <section class="ofc-files" classList={{ "ofc-files--drag": drag() }} aria-label="打印文件"
      onDragOver={event => { event.preventDefault(); if (!busy()) setDrag(true); }}
      onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDrag(false); }}
      onDrop={event => { event.preventDefault(); setDrag(false); void add(Array.from(event.dataTransfer?.files ?? [])); }}>
      <input id="ctl-print-file" ref={picker} type="file" hidden disabled={busy()} multiple={!props.form.overprint}
        accept={props.form.overprint ? ".pdf,application/pdf" : ".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png"}
        onChange={event => { const files = Array.from(event.currentTarget.files ?? []); event.currentTarget.value = ""; void add(files, replaceFiles); }} />
      <div class="ofc-fileHeader">
        <div>
          <h2>{props.form.overprint ? "批阅痕迹 PDF" : "打印文件"}</h2>
          <p>{sources().length ? `${sources().length} 个文件 · ${total()} 页${selectedCount() && selectedCount() !== total() ? ` · 已选 ${selectedCount()} 页` : ""}` : props.form.overprint ? "选择与原卷尺寸和页序一致的 PDF" : "拖入 PDF、JPG 或 PNG"}</p>
        </div>
        <div class="ofc-fileActions">
          <Show when={sources().length && !props.form.overprint}>
            <button type="button" class="ctl-clear" disabled={busy()} onClick={() => { replaceFiles = true; picker.click(); }}>更换</button>
            <button type="button" class="ctl-clear" disabled={busy()} onClick={clearFiles}>清空</button>
          </Show>
          <button type="button" class="ctl-quiet" disabled={busy()} onClick={() => { replaceFiles = false; picker.click(); }}>
            {sources().length ? props.form.overprint ? "更换文件" : "追加文件" : "选择文件"}
          </button>
        </div>
      </div>
      <Show when={sources().length}>
        <ol class="ofc-fileList">
          <For each={sources()}>{(source, index) => (
            <li>
              <span title={source.file.name}>{source.file.name}</span>
              <small>{source.pageCount} 页</small>
              <Show when={!props.form.overprint}>
                <button type="button" class="ctl-clear" disabled={busy() || index() === 0}
                  title="上移" aria-label={`上移 ${source.file.name}`} onClick={() => move(index(), index() - 1)}>↑</button>
                <button type="button" class="ctl-clear" disabled={busy() || index() >= sources().length - 1}
                  title="下移" aria-label={`下移 ${source.file.name}`} onClick={() => move(index(), index() + 1)}>↓</button>
              </Show>
              <button type="button" class="ctl-clear" disabled={busy()} aria-label={`移除 ${source.file.name}`} onClick={() => remove(source)}>移除</button>
            </li>
          )}</For>
        </ol>
      </Show>
      <Show when={loading() || composing()}><p role="status">{loading() ? "正在读取文件…" : "正在生成打印预览…"}</p></Show>
      <Show when={fileError() || layoutError()}><p class="ctl-err" role="alert">{fileError() || layoutError()}</p></Show>
    </section>
  );
};
