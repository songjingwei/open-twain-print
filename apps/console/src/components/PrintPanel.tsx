import { createEffect, createMemo, createSignal, For, on, onCleanup, Show, type Component } from "solid-js";
import type { PrintOffsetMm } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { fitsRange, resolvedPrintPaperTray } from "../lib/deviceOptions";
import { paperTrayLabel as formatTray } from "../lib/labels";
import {
  declaredMockScenarios,
  mockPrintScenarioHint,
  mockPrintScenarioLabel,
  type ConsolePrintOptions,
  type MockPrintScenario,
} from "../lib/mockScenarios";
import { pdfPrecheck, validatePdfFile } from "../lib/pdfFile";
import { formatUserError } from "../lib/errors";
import { PresetBar, type PresetValues } from "./PresetBar";
import { A4 } from "../lib/overlayGeometry";

export type PrintFormState = {
  paperKey?: string;
  widthMm?: number;
  heightMm?: number;
  duplexEdge?: "shortEdge" | "longEdge";
  scaling?: "none" | "fit";
  offsetX: number;
  offsetY: number;
  paperTray?: string;
  copies?: number;
  duplex?: boolean;
  color?: boolean;
  mockScenario: MockPrintScenario | "";
};

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function IconUpload(props: { class?: string }) {
  return (
    <svg
      class={props.class}
      width="28"
      height="28"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M12 3v12" />
      <path d="M7 8l5-5 5 5" />
      <path d="M5 21h14" />
    </svg>
  );
}

function clampOffset(n: number): number {
  if (!Number.isFinite(n)) return 0;
  return Math.min(10, Math.max(-10, Math.round(n * 10) / 10));
}

export function printOffsetFromForm(form: PrintFormState): PrintOffsetMm {
  return { x: clampOffset(form.offsetX), y: clampOffset(form.offsetY) };
}

function selectedPaperTray(
  form: PrintFormState,
  caps: import("../hooks/useConsole").Capabilities | null,
): string {
  const trays = caps?.paperTrays ?? [];
  if (form.paperTray && trays.includes(form.paperTray)) return form.paperTray;
  return resolvedPrintPaperTray(caps);
}

function clampCopies(raw: number | undefined, range?: { min: number; max: number }): number {
  const min = range && Number.isFinite(range.min) ? Math.max(1, Math.floor(range.min)) : 1;
  const max = range && Number.isFinite(range.max) ? Math.max(min, Math.floor(range.max)) : 99;
  const n = Number.isFinite(raw) ? Math.floor(raw as number) : min;
  return Math.min(max, Math.max(min, n));
}

function pickBoolean(preferred: boolean | undefined, allowed: boolean[] | undefined, fallback: boolean): boolean {
  if (allowed && allowed.length) {
    if (preferred !== undefined && allowed.includes(preferred)) return preferred;
    if (allowed.includes(fallback)) return fallback;
    return allowed[0]!;
  }
  return preferred ?? fallback;
}

const mediaKey = (s: typeof A4 | {widthMm:number; heightMm:number}) => `${s.widthMm}×${s.heightMm}`;

type PrintCaps = import("../hooks/useConsole").Capabilities | null;

function selectedRange(form: PrintFormState, caps: PrintCaps) {
  const ranges = caps?.printPaperSizes?.customRanges ?? [];
  return ranges.find((_, i) => form.paperKey === `custom:${i}`) ?? (!caps?.printOptions?.mediaSizes?.length ? ranges[0] : undefined);
}

export function validMedia(form: PrintFormState, caps: PrintCaps) {
  const range = selectedRange(form, caps);
  const width = form.widthMm ?? 210, height = form.heightMm ?? 297;
  return !range || (width <= height && fitsRange(range, width, height));
}

export function printMedia(form: PrintFormState, caps: PrintCaps) {
  if (selectedRange(form, caps) && validMedia(form, caps)) return {widthMm: form.widthMm ?? 210, heightMm: form.heightMm ?? 297};
  const sizes = caps?.printOptions?.mediaSizes ?? [];
  return sizes.find(s => mediaKey(s) === form.paperKey) ?? sizes.find(s => mediaKey(s) === mediaKey(A4)) ?? sizes[0] ?? A4;
}

export function printOptionsFromForm(
  form: PrintFormState,
  ctx?: {
    mockDevice: boolean;
    mockPrintScenarios?: string[];
    caps: import("../hooks/useConsole").Capabilities | null;
  },
): ConsolePrintOptions {
  const printCaps = ctx?.caps?.printOptions;
  const base: ConsolePrintOptions = {
    paperTray: selectedPaperTray(form, ctx?.caps ?? null),
    mediaSize: printMedia(form, ctx?.caps ?? null),
    scaling: form.scaling === "fit" && printCaps?.scalingModes?.includes("fit") ? "fit" : "none",
    offsetMm: printOffsetFromForm(form),
    copies: clampCopies(form.copies, printCaps?.copies),
    duplex: pickBoolean(form.duplex, printCaps?.duplex, false),
    color: pickBoolean(form.color, printCaps?.color, printCaps?.color?.includes(true) ?? true),
  };
  const edges = printCaps?.duplexEdges;
  if (base.duplex && edges?.length) base.duplexEdge = form.duplexEdge && edges.includes(form.duplexEdge) ? form.duplexEdge : edges[0];
  if (!ctx?.mockDevice) return base;
  const scenarios = declaredMockScenarios(ctx.mockPrintScenarios);
  const scenario = form.mockScenario || "normal";
  if (scenarios && scenario !== "normal" && scenarios.includes(scenario)) {
    base.mockScenario = scenario;
  }
  return base;
}

export const PrintPanel: Component<{
  c: ConsoleStore;
  office?: boolean;
  pdf: File | null;
  onPdf: (file: File | null) => void;
  disabled: boolean;
  form: PrintFormState;
  onChange: (patch: Partial<PrintFormState>) => void;
  fileError: string | null;
  onFileError: (message: string | null) => void;
  validating: boolean;
  onValidating: (v: boolean) => void;
}> = (props) => {
  const [dragOver, setDragOver] = createSignal(false);
  let pickSeq = 0;

  const trayChoices = () => props.c.capabilities()?.paperTrays ?? [];
  const trayId = () => selectedPaperTray(props.form, props.c.capabilities() ?? null);
  const trayLabel = () => formatTray(trayId());

  const scenarioChoices = () =>
    !props.office && props.c.device()?.mock === true
      ? declaredMockScenarios(props.c.capabilities()?.mockPrintScenarios)
      : null;

  const printCaps = () => props.c.capabilities()?.printOptions;
  const range = () => selectedRange(props.form, props.c.capabilities());
  const selectedKey = () => range() ? `custom:${props.c.capabilities()?.printPaperSizes?.customRanges.indexOf(range()!)}`
    : mediaKey(printMedia(props.form, props.c.capabilities()));
  const copyRange = () => printCaps()?.copies;
  const showCopies = () => {
    const range = copyRange();
    return !!range && range.max > range.min;
  };
  const duplexChoices = () => printCaps()?.duplex ?? [];
  const colorChoices = () => printCaps()?.color ?? [];
  const copiesValue = () => clampCopies(props.form.copies, copyRange());
  const duplexValue = () => pickBoolean(props.form.duplex, duplexChoices(), false);
  const colorValue = () => pickBoolean(props.form.color, colorChoices(), true);
  const [notice, setNotice] = createSignal("");
  const [saving, setSaving] = createSignal(false);
  const actualSize = () => printOptionsFromForm(props.form, {caps:props.c.capabilities(), mockDevice:false}).scaling === "none";
  function capturePreset(): PresetValues | undefined {
    const caps = props.c.capabilities();
    if (!caps?.printOptions || !validMedia(props.form, caps)) return;
    const {paperTray, copies, color, duplex, duplexEdge, scaling, mediaSize} = printOptionsFromForm(props.form, {caps, mockDevice:false});
    return {paperTray, copies, color, duplex, duplexEdge:duplex ? duplexEdge ?? "longEdge" : undefined, scaling:scaling === "fit" ? "fit" : "none",
      widthMm:mediaSize!.widthMm, heightMm:mediaSize!.heightMm};
  }
  function applyPreset(p: PresetValues) {
    const c = printCaps();
    if (!c?.copies || !c.color?.includes(p.color!) || !c.duplex?.includes(p.duplex!) || !c.scalingModes?.includes(p.scaling!) ||
        (p.paperTray && !trayChoices().includes(p.paperTray)) || p.copies! < c.copies.min || p.copies! > c.copies.max ||
        (p.duplex && !(c.duplexEdges ?? ["longEdge"]).includes(p.duplexEdge!))) return false;
    let paperKey = selectedKey();
    if (p.widthMm && p.heightMm) {
      const size = c.mediaSizes.find(m => m.widthMm === p.widthMm && m.heightMm === p.heightMm);
      const i = props.c.capabilities()?.printPaperSizes?.customRanges.findIndex(r => fitsRange(r, p.widthMm!, p.heightMm!)) ?? -1;
      if (!size && i < 0) return false;
      paperKey = size ? mediaKey(size) : `custom:${i}`;
    }
    props.onChange({paperKey, widthMm:p.widthMm ?? props.form.widthMm, heightMm:p.heightMm ?? props.form.heightMm,
      paperTray:p.paperTray ?? trayId(), copies:p.copies, color:p.color, duplex:p.duplex, duplexEdge:p.duplexEdge,
      scaling:p.scaling, offsetX:0, offsetY:0});
    return true;
  }
  let revision = 0;
  onCleanup(() => revision++);
  const pathKey = createMemo(() => JSON.stringify([props.c.device()?.deviceId, trayId(), selectedKey(), duplexValue(),
    props.form.duplexEdge, props.form.widthMm, props.form.heightMm, actualSize()]));
  createEffect(on([() => props.pdf, pathKey], () => {
    revision++;
    props.onChange({offsetX:0, offsetY:0});
    setNotice("");
  }, {defer:true}));
  createEffect(on(createMemo(() => `${props.form.offsetX},${props.form.offsetY}`), () => {
    revision++;
    setNotice("");
  }, {defer:true}));

  async function calibrate(action: "read" | "save" | "delete") {
    const device = props.c.device();
    const caps = props.c.capabilities();
    if (!device || !caps || saving() || !actualSize() || !validMedia(props.form, caps)) return;
    const options = printOptionsFromForm(props.form, {caps, mockDevice:false});
    const path = `${device.name} · ${formatTray(options.paperTray!)} · ${mediaKey(options.mediaSize!)} mm · ${options.duplex ? (options.duplexEdge === "shortEdge" ? "双面短边" : "双面长边") : "单面"}`;
    const change = action === "save" ? `保存并覆盖偏移 X ${options.offsetMm!.x} / Y ${options.offsetMm!.y} mm` : "删除已保存的偏移";
    if (action !== "read" && !window.confirm(`${path}\n确认${change}？`)) return;
    const start = revision;
    setSaving(true);
    try {
      const response = await fetch(`/api/v1/print/calibrations/${action}`, {
        method:"POST", credentials:"omit", redirect:"error", mode:"same-origin",
        headers:{"Content-Type":"application/json", "X-OTP-Local":"1"},
        body:JSON.stringify({deviceId:device.deviceId, options}),
      });
      if (!response.ok) throw new Error("无法处理校准值，请刷新设备并检查本机服务版本。");
      const result = await response.json();
      if (start !== revision) return;
      if (action === "delete") props.onChange({offsetX:0, offsetY:0});
      if (action === "read" && result.found) props.onChange({offsetX:result.x, offsetY:result.y});
      setNotice(action === "save" ? "已保存到本机。" : action === "delete" ? "已删除，当前偏移已归零。" :
        result.found ? "已应用保存的偏移，请试印核对。" : "此纸路还没有保存的偏移。");
    } catch (error) {
      if (start === revision) setNotice(formatUserError(error));
    } finally { setSaving(false); }
  }

  createEffect(() => {
    const trays = trayChoices();
    if (props.form.paperTray && !trays.includes(props.form.paperTray)) {
      props.onChange({ paperTray: undefined });
    }
    if (!props.c.device()?.mock) {
      if (props.form.mockScenario) {
        props.onChange({ mockScenario: "" });
      }
    }
  });

  const samplePages = () => {
    const job = props.c.scanJobs().find((j) => j.jobId === props.c.selectedScanJobId());
    return job?.status === "completed" && job.pageCount > 0 ? job.pageCount : 1;
  };

  const sampleKey = () => `${props.c.selectedScanJobId() ?? ""}:${samplePages()}`;
  let sample: { key: string; file: File } | undefined;
  createEffect(() => {
    const key = sampleKey();
    if (sample && sample.key !== key) {
      if (props.pdf === sample.file) props.onPdf(null);
      sample = undefined;
    }
  });

  const loadSample = async () => {
    const key = sampleKey();
    const pages = samplePages();
    const seq = ++pickSeq;
    props.onFileError(null);
    props.onValidating(true);
    try {
      const blob = await props.c.mockMarksPdf(pages);
      const file = new File([blob], `模拟批阅痕迹-${pages}页.pdf`, { type: blob.type });
      const err = await validatePdfFile(file);
      if (seq !== pickSeq || key !== sampleKey()) return;
      if (err) {
        props.onFileError(err);
        return;
      }
      sample = { key, file };
      props.onPdf(file);
    } catch (err) {
      if (seq === pickSeq) props.onFileError(formatUserError(err));
    } finally {
      if (seq === pickSeq) props.onValidating(false);
    }
  };

  const beginPick = async (file: File | undefined) => {
    const seq = ++pickSeq;
    props.onFileError(null);
    if (!file) return;

    const quick = pdfPrecheck(file);
    if (quick) {
      props.onPdf(null);
      props.onFileError(quick);
      return;
    }

    props.onValidating(true);
    props.onPdf(null);
    try {
      const err = await validatePdfFile(file);
      if (seq !== pickSeq) return;
      if (err) {
        props.onPdf(null);
        props.onFileError(err);
        return;
      }
      props.onPdf(file);
    } finally {
      if (seq === pickSeq) props.onValidating(false);
    }
  };

  onCleanup(() => {
    pickSeq += 1;
  });

  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    setDragOver(false);
    if (props.disabled || props.validating) return;
    void beginPick(e.dataTransfer?.files?.[0]);
  };

  const setOffsetX = (raw: number) =>
    props.onChange({ offsetX: clampOffset(raw) });
  const setOffsetY = (raw: number) =>
    props.onChange({ offsetY: clampOffset(raw) });

  return (
    <div class="ctl-print">
      <p class="ctl-hint">
        <Show
          when={props.office}
          fallback={
            <>
              纸盒 {trayLabel()}。套印时请核对纸张尺寸和进纸方向。
            </>
          }
        >
          套印请使用原尺寸，并核对原卷顺序和进纸方向。
          <Show when={props.c.device()?.mock}>
            {" "}当前为模拟打印，不会实际出纸。
          </Show>
        </Show>
        <Show when={props.c.device()?.mock === false && !props.c.device()?.discoveryOnly}>
          {" "}请使用 1–50 页与纸张同尺寸的竖版 PDF。任务完成表示系统已接收，请核对实际出纸。
        </Show>
      </p>

      <div
        class={`ctl-drop ${dragOver() ? "ctl-drop--drag" : ""} ${props.pdf ? "ctl-drop--has" : ""}`}
        onDragOver={(e) => {
          e.preventDefault();
          if (!props.disabled && !props.validating) setDragOver(true);
        }}
        onDragLeave={() => setDragOver(false)}
        onDrop={onDrop}
      >
        <Show
          when={props.pdf}
          fallback={
            <>
              <label class="ctl-drop-hit" for="ctl-print-file">
                <input
                  id="ctl-print-file"
                  type="file"
                  accept="application/pdf"
                  disabled={props.disabled || props.validating}
                  onChange={(e) => void beginPick(e.currentTarget.files?.[0])}
                />
                <IconUpload class="ctl-drop-icon" />
                <p class="ctl-drop-title">
                  {props.validating ? "正在校验 PDF…" : "拖放 PDF 到此处"}
                </p>
                <p class="ctl-drop-sub">或点击选择 · 最大 10 MB · 仅 PDF</p>
              </label>
            </>
          }
        >
          {(file) => (
            <div class="ctl-file-row">
              <div style={{ "min-width": 0, flex: 1 }}>
                <p class="ctl-file-name" title={file().name}>
                  {file().name}
                </p>
                <p class="ctl-file-meta">{formatSize(file().size)}</p>
              </div>
              <button
                type="button"
                class="ctl-clear"
                disabled={props.disabled || props.validating}
                onClick={() => {
                  pickSeq += 1;
                  props.onFileError(null);
                  props.onValidating(false);
                  props.onPdf(null);
                }}
              >
                清除
              </button>
            </div>
          )}
        </Show>
      </div>

      <Show when={!props.office && props.c.device()?.mock && !props.pdf}>
        <button
          type="button"
          class="ctl-opt ctl-sample"
          disabled={props.disabled || props.validating}
          onClick={() => void loadSample()}
        >
          使用模拟批阅痕迹 PDF（{samplePages()} 页）
        </button>
      </Show>

      <Show when={props.fileError}>
        {(msg) => (
          <p class="ctl-err" role="alert">
            {msg()}
          </p>
        )}
      </Show>

      <Show when={scenarioChoices()}>
        <div class="ctl-row">
          <span class="ctl-row-label" id="ctl-print-scenario-label">
            模拟场景
          </span>
          <div class="ctl-row-ctrl ctl-scenario-grid">
            <For each={scenarioChoices()!}>
              {(id) => (
                <button
                  type="button"
                  class={`ctl-opt ctl-opt--compact ${
                    (props.form.mockScenario || "") === id ||
                    (!props.form.mockScenario && id === "normal")
                      ? "ctl-opt--on"
                      : ""
                  }`}
                  disabled={props.disabled}
                  onClick={() =>
                    props.onChange({ mockScenario: id as MockPrintScenario })
                  }
                >
                  {mockPrintScenarioLabel(id)}
                </button>
              )}
            </For>
          </div>
        </div>
        <Show
          when={mockPrintScenarioHint(
            (props.form.mockScenario || "normal") as MockPrintScenario,
          )}
        >
          {(hint) => (
            <p class="ctl-scenario-hint" role="note">
              {hint()}
            </p>
          )}
        </Show>
      </Show>

      <Show when={showCopies()}>
        <div class="ctl-row">
          <label class="ctl-row-label" for="ctl-print-copies">
            份数
          </label>
          <div class="ctl-row-ctrl ctl-row-ctrl--wide">
            <div class="ctl-stepper">
              <button
                type="button"
                class="ctl-stepper-btn"
                disabled={props.disabled || copiesValue() <= (copyRange()?.min ?? 1)}
                aria-label="减少份数"
                onClick={() => props.onChange({ copies: copiesValue() - 1 })}
              >
                −
              </button>
              <input
                id="ctl-print-copies"
                class="ctl-stepper-input"
                type="number"
                min={copyRange()?.min ?? 1}
                max={copyRange()?.max ?? 99}
                disabled={props.disabled}
                value={copiesValue()}
                onInput={(e) => props.onChange({ copies: clampCopies(Number(e.currentTarget.value), copyRange()) })}
                onBlur={(e) => props.onChange({ copies: clampCopies(Number(e.currentTarget.value), copyRange()) })}
              />
              <button
                type="button"
                class="ctl-stepper-btn"
                disabled={props.disabled || copiesValue() >= (copyRange()?.max ?? 99)}
                aria-label="增加份数"
                onClick={() => props.onChange({ copies: copiesValue() + 1 })}
              >
                +
              </button>
            </div>
          </div>
        </div>
      </Show>

      <Show when={colorChoices().length > 1}>
        <div class="ctl-row">
          <span class="ctl-row-label" id="ctl-print-color-label">色彩</span>
          <div class="ctl-row-ctrl" role="radiogroup" aria-labelledby="ctl-print-color-label">
            <For each={colorChoices()}>
              {(value) => (
                <button
                  type="button"
                  class={`ctl-opt ${colorValue() === value ? "ctl-opt--on" : ""}`}
                  disabled={props.disabled}
                  role="radio"
                  aria-checked={colorValue() === value}
                  onClick={() => props.onChange({ color: value })}
                >
                  {value ? "彩色" : "黑白"}
                </button>
              )}
            </For>
          </div>
        </div>
      </Show>

      <Show when={duplexChoices().length > 1}>
        <div class="ctl-row">
          <span class="ctl-row-label" id="ctl-print-duplex-label">单双面</span>
          <div class="ctl-row-ctrl" role="radiogroup" aria-labelledby="ctl-print-duplex-label">
            <For each={duplexChoices()}>
              {(value) => (
                <button
                  type="button"
                  class={`ctl-opt ${duplexValue() === value ? "ctl-opt--on" : ""}`}
                  disabled={props.disabled}
                  role="radio"
                  aria-checked={duplexValue() === value}
                  onClick={() => props.onChange({ duplex: value })}
                >
                  {value ? "双面" : "单面"}
                </button>
              )}
            </For>
          </div>
        </div>
      </Show>

      <fieldset class="paper-settings" disabled={props.disabled}>
        <legend>纸张与翻转</legend>
        <PresetBar kind="print" disabled={props.disabled || !printCaps()} capture={capturePreset} apply={applyPreset}/>
        <label>纸张大小
          <select value={selectedKey()} onChange={e => props.onChange({paperKey:e.currentTarget.value, widthMm:undefined, heightMm:undefined})}>
            <For each={printCaps()?.mediaSizes ?? [A4]}>{size => <option value={mediaKey(size)}>
              {props.c.capabilities()?.printPaperSizes?.sizes.find(s => mediaKey(s) === mediaKey(size))?.name} {mediaKey(size)} mm
            </option>}</For>
            <For each={props.c.capabilities()?.printPaperSizes?.customRanges}>{(_, i) => <option value={`custom:${i()}`}>自定义尺寸 {i()+1}</option>}</For>
          </select>
        </label>
        <Show when={range()}>{r => <>
          <div class="paper-pair">
            <label>宽（mm）<input type="number" step={r().stepWidthMm ?? "any"} min={r().minWidthMm ?? 0} max={r().maxWidthMm} value={props.form.widthMm ?? 210} onInput={e => props.onChange({widthMm:e.currentTarget.valueAsNumber})}/></label>
            <label>高（mm）<input type="number" step={r().stepHeightMm ?? "any"} min={r().minHeightMm ?? 0} max={r().maxHeightMm} value={props.form.heightMm ?? 297} onInput={e => props.onChange({heightMm:e.currentTarget.valueAsNumber})}/></label>
          </div>
          <small>竖向 · 宽 {r().minWidthMm ?? 0}–{r().maxWidthMm} · 高 {r().minHeightMm ?? 0}–{r().maxHeightMm} mm</small>
          <Show when={!validMedia(props.form, props.c.capabilities())}><small role="alert">请检查尺寸和步长，宽度不能大于高度。</small></Show>
        </>}</Show>
        <Show when={printCaps()?.scalingModes?.includes("fit")}>
          <label>缩放<select value={props.form.scaling ?? "none"} onChange={e => props.onChange({scaling:e.currentTarget.value === "fit" ? "fit" : "none"})}>
            <option value="none">原尺寸</option><option value="fit">适合纸张</option>
          </select></label>
          <Show when={props.form.scaling === "fit"}><small>缩放可能改变套印位置，预览不含驱动缩放。</small></Show>
        </Show>
        <Show when={duplexValue() && printCaps()?.duplexEdges?.length}>
          <label>双面翻转<select value={printCaps()?.duplexEdges?.includes(props.form.duplexEdge ?? "longEdge") ? props.form.duplexEdge ?? "longEdge" : printCaps()?.duplexEdges?.[0]} onChange={e => props.onChange({duplexEdge:e.currentTarget.value === "shortEdge" ? "shortEdge" : "longEdge"})}>
            <For each={printCaps()?.duplexEdges}>{edge => <option value={edge}>{edge === "shortEdge" ? "短边翻转" : "长边翻转"}</option>}</For>
          </select></label>
        </Show>
      </fieldset>
      <Show when={trayChoices().length > 0}>
        <div class="ctl-field">
          <label class="ctl-label" for="ctl-print-tray">
            纸盒
          </label>
          <select
            id="ctl-print-tray"
            class="ctl-num"
            style={{ "max-width": "100%", "text-align": "left" }}
            disabled={props.disabled}
            value={trayId()}
            onChange={(e) => props.onChange({ paperTray: e.currentTarget.value })}
          >
            <For each={trayChoices()}>
              {(id) => <option value={id}>{formatTray(id)}</option>}
            </For>
          </select>
          <Show when={trayId().startsWith("ipp:")}>
            <p class="ctl-hint">IPP 直印将绕过 Windows 队列，局域网传输可能未加密。请在打印机上核对任务。</p>
          </Show>
        </div>
      </Show>

      <Show when={printCaps()?.offsetMm || !props.office}>
      <div class="ctl-field paper-settings">
        <strong>套印偏移 (mm)</strong>
        <small>向右、向下为正。换文件或纸路后偏移归零，请试印核对。</small>
        <div class="ctl-offset-row">
          <div>
            <label class="ctl-label" for="ctl-off-x">
              水平
            </label>
            <input
              id="ctl-off-x"
              class="ctl-num"
              style={{ "max-width": "100%" }}
              type="number"
              min={-10}
              max={10}
              step={0.1}
              disabled={props.disabled}
              value={props.form.offsetX}
              onInput={(e) => setOffsetX(Number(e.currentTarget.value))}
              onBlur={(e) => setOffsetX(Number(e.currentTarget.value))}
            />
          </div>
          <div>
            <label class="ctl-label" for="ctl-off-y">
              垂直
            </label>
            <input
              id="ctl-off-y"
              class="ctl-num"
              style={{ "max-width": "100%" }}
              type="number"
              min={-10}
              max={10}
              step={0.1}
              disabled={props.disabled}
              value={props.form.offsetY}
              onInput={(e) => setOffsetY(Number(e.currentTarget.value))}
              onBlur={(e) => setOffsetY(Number(e.currentTarget.value))}
            />
          </div>
        </div>
        <fieldset class="preset-actions" disabled={props.disabled || saving() || !actualSize() || !validMedia(props.form, props.c.capabilities())}>
          <button type="button" onClick={() => void calibrate("read")}>读取并应用</button>
          <button type="button" onClick={() => void calibrate("save")}>保存</button>
          <button type="button" onClick={() => void calibrate("delete")}>删除</button>
        </fieldset>
        <button type="button" class="ctl-opt" disabled={props.disabled || saving()} onClick={() => props.onChange({offsetX:0, offsetY:0})}>当前偏移归零</button>
        <small role="status">{notice() || (actualSize() ? "按打印机、纸盒、纸型和翻边保存。" : "请先选择原尺寸，再管理校准值。")}</small>
      </div>
      </Show>
    </div>
  );
};
