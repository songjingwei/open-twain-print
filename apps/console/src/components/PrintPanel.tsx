import { createEffect, createMemo, createSignal, For, on, onCleanup, onMount, Show, type Component } from "solid-js";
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
import { printGrids, type PagesPerSheet } from "../lib/printDocument";

export type PrintFormState = {
  overprint?: boolean;
  pageRange?: string;
  perSheet?: PagesPerSheet;
  landscape?: boolean;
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

const OffsetStepper: Component<{
  id: string;
  label: string;
  value: number;
  disabled: boolean;
  decreaseLabel: string;
  increaseLabel: string;
  onChange: (value: number) => void;
}> = (props) => {
  let input!: HTMLInputElement;
  const current = () => clampOffset(props.value);
  const sync = (force = false) => {
    if (!input) return;
    if (!force && document.activeElement === input) return;
    const value = String(current());
    if (input.value !== value) input.value = value;
  };
  onMount(() => sync(true));
  createEffect(() => {
    props.value;
    sync();
  });
  const commit = (raw: number) => {
    const value = clampOffset(raw);
    input.value = String(value);
    props.onChange(value);
  };
  return (
    <div class="ctl-offset-field">
      <label class="ctl-label" for={props.id}>{props.label}</label>
      <div class="ctl-stepper ctl-stepper--offset">
        <button
          type="button"
          class="ctl-stepper-btn"
          disabled={props.disabled || current() <= -10}
          aria-label={props.decreaseLabel}
          onClick={() => commit(current() - 0.1)}
        >−</button>
        <input
          ref={input}
          id={props.id}
          class="ctl-stepper-input"
          type="number"
          min={-10}
          max={10}
          step={0.1}
          disabled={props.disabled}
          onInput={e => {
            const value = e.currentTarget.valueAsNumber;
            if (Number.isFinite(value)) props.onChange(clampOffset(value));
          }}
          onKeyDown={e => { if (e.key === "Enter") e.currentTarget.blur(); }}
          onBlur={e => commit(e.currentTarget.valueAsNumber)}
        />
        <button
          type="button"
          class="ctl-stepper-btn"
          disabled={props.disabled || current() >= 10}
          aria-label={props.increaseLabel}
          onClick={() => commit(current() + 0.1)}
        >+</button>
      </div>
    </div>
  );
};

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
    scaling: !form.overprint && form.scaling === "fit" && printCaps?.scalingModes?.includes("fit") ? "fit" : "none",
    offsetMm: printOffsetFromForm(form),
    copies: form.overprint ? 1 : clampCopies(form.copies, printCaps?.copies),
    duplex: form.overprint ? false : pickBoolean(form.duplex, printCaps?.duplex, false),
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
  const duplexValue = () => !props.form.overprint && pickBoolean(props.form.duplex, duplexChoices(), false);
  const colorValue = () => pickBoolean(props.form.color, colorChoices(), true);
  const [notice, setNotice] = createSignal("");
  const [saving, setSaving] = createSignal(false);
  const actualSize = () => printOptionsFromForm(props.form, {caps:props.c.capabilities(), mockDevice:false}).scaling === "none";
  function capturePreset(): PresetValues | undefined {
    const caps = props.c.capabilities();
    if (!caps?.printOptions || !validMedia(props.form, caps)) return;
    const {paperTray, copies, color, duplex, duplexEdge, scaling, mediaSize} = printOptionsFromForm(props.form, {caps, mockDevice:false});
    const layoutScale = props.office && !props.form.overprint ? props.form.scaling ?? "fit" : scaling;
    return {paperTray, copies, color, duplex, duplexEdge:duplex ? duplexEdge ?? "longEdge" : undefined, scaling:layoutScale === "fit" ? "fit" : "none",
      widthMm:mediaSize!.widthMm, heightMm:mediaSize!.heightMm};
  }
  function applyPreset(p: PresetValues) {
    const c = printCaps();
    if (!c?.copies || !c.color?.includes(p.color!) || !c.duplex?.includes(p.duplex!) || (!props.office && !c.scalingModes?.includes(p.scaling!)) ||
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

  return (
    <div class="ctl-print">
      <Show when={props.office}>
        <div class="ofc-mode" role="group" aria-label="打印方式">
          <button type="button" aria-pressed={!props.form.overprint} disabled={props.disabled || props.validating} onClick={() => props.onChange({ overprint: false, offsetX: 0, offsetY: 0 })}>普通打印</button>
          <button type="button" aria-pressed={!!props.form.overprint} disabled={props.disabled || props.validating} onClick={() => props.onChange({ overprint: true, offsetX: 0, offsetY: 0 })}>原卷套印</button>
        </div>
        <Show when={props.form.overprint}><p class="ctl-hint">按原卷顺序装纸。批阅痕迹按原尺寸、单面、每张一页打印。</p></Show>
      </Show>
      <Show when={!props.office}>
      <p class="ctl-hint" hidden={props.office && props.c.device()?.mock !== false}>
        <Show when={!props.office}>纸盒 {trayLabel()}。套印时请核对纸张尺寸和进纸方向。</Show>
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
      </Show>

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

      <Show when={showCopies() && !props.form.overprint}>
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
                onKeyDown={e => { if (e.key === "Enter") e.currentTarget.blur(); }}
                onBlur={e => {
                  const input = e.currentTarget;
                  const value = clampCopies(input.valueAsNumber, copyRange());
                  input.value = String(value);
                  props.onChange({ copies: value });
                }}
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

      <Show when={duplexChoices().length > 1 && !props.form.overprint}>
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

      <div class="ctl-row">
        <label class="ctl-row-label" for="ctl-print-paper">纸张</label>
        <div class="ctl-row-ctrl ctl-row-ctrl--wide ctl-row-ctrl--fill">
          <select id="ctl-print-paper" class="ctl-select" disabled={props.disabled} value={selectedKey()} onChange={e => props.onChange({paperKey:e.currentTarget.value, widthMm:undefined, heightMm:undefined})}>
            <For each={printCaps()?.mediaSizes ?? [A4]}>{size => <option value={mediaKey(size)}>
              {props.c.capabilities()?.printPaperSizes?.sizes.find(s => mediaKey(s) === mediaKey(size))?.name} {mediaKey(size)} mm
            </option>}</For>
            <For each={props.c.capabilities()?.printPaperSizes?.customRanges}>{(_, i) => <option value={`custom:${i()}`}>自定义尺寸 {i()+1}</option>}</For>
          </select>
        </div>
      </div>
      <Show when={range()}>{r => <>
        <div class="paper-pair paper-pair--plain">
          <label>宽（mm）<input type="number" step={r().stepWidthMm ?? "any"} min={r().minWidthMm ?? 0} max={r().maxWidthMm} disabled={props.disabled} value={props.form.widthMm ?? 210} onInput={e => props.onChange({widthMm:e.currentTarget.valueAsNumber})}/></label>
          <label>高（mm）<input type="number" step={r().stepHeightMm ?? "any"} min={r().minHeightMm ?? 0} max={r().maxHeightMm} disabled={props.disabled} value={props.form.heightMm ?? 297} onInput={e => props.onChange({heightMm:e.currentTarget.valueAsNumber})}/></label>
        </div>
        <p class="ctl-field-note">竖向 · 宽 {r().minWidthMm ?? 0}–{r().maxWidthMm} · 高 {r().minHeightMm ?? 0}–{r().maxHeightMm} mm</p>
        <Show when={!validMedia(props.form, props.c.capabilities())}><p class="ctl-err" role="alert">请检查尺寸和步长，宽度不能大于高度。</p></Show>
      </>}</Show>

      <Show when={trayChoices().length > 0}>
        <div class="ctl-row">
          <label class="ctl-row-label" for="ctl-print-tray">纸盒</label>
          <div class="ctl-row-ctrl ctl-row-ctrl--wide ctl-row-ctrl--fill">
            <select
              id="ctl-print-tray"
              class="ctl-select"
              disabled={props.disabled}
              value={trayId()}
              onChange={(e) => props.onChange({ paperTray: e.currentTarget.value })}
            >
              <For each={trayChoices()}>
                {(id) => <option value={id}>{formatTray(id)}</option>}
              </For>
            </select>
          </div>
        </div>
        <Show when={trayId().startsWith("ipp:")}>
          <p class="ctl-hint">IPP 直印将绕过 Windows 队列，局域网传输可能未加密。请在打印机上核对任务。</p>
        </Show>
      </Show>

      <Show when={!props.office && printCaps()?.scalingModes?.includes("fit")}>
        <div class="ctl-row">
          <label class="ctl-row-label" for="ctl-print-scaling">缩放</label>
          <div class="ctl-row-ctrl ctl-row-ctrl--wide ctl-row-ctrl--fill">
            <select id="ctl-print-scaling" class="ctl-select" disabled={props.disabled} value={props.form.scaling ?? "none"} onChange={e => props.onChange({scaling:e.currentTarget.value === "fit" ? "fit" : "none"})}>
              <option value="none">原尺寸</option><option value="fit">适合纸张</option>
            </select>
          </div>
        </div>
        <Show when={props.form.scaling === "fit"}><p class="ctl-field-note">缩放可能改变套印位置，预览不含驱动缩放。</p></Show>
      </Show>

      <PresetBar kind="print" office={props.office} overprint={props.form.overprint} disabled={props.disabled || !printCaps()} capture={capturePreset} apply={applyPreset}/>

      <Show when={!props.form.overprint}>
      <details class="ctl-fold">
        <summary><span>{props.office ? "版式与页码" : "高级设置"}</span><Show when={props.office}><small>{props.form.landscape ? "横向" : "纵向"} · {(props.form.perSheet ?? 1) === 1 ? "每张 1 页" : `每张 ${props.form.perSheet} 页`}</small></Show></summary>
        <div class="ctl-fold-body ctl-layout">
          <Show when={props.office}>
            <div class="paper-pair paper-pair--plain">
              <label>方向<select class="ctl-select" disabled={props.disabled} value={props.form.landscape ? "landscape" : "portrait"} onChange={e => props.onChange({ landscape: e.currentTarget.value === "landscape" })}><option value="portrait">纵向</option><option value="landscape">横向</option></select></label>
              <label>每张页数<select class="ctl-select" disabled={props.disabled} value={props.form.perSheet ?? 1} onChange={e => props.onChange({ perSheet: Number(e.currentTarget.value) as PagesPerSheet })}><For each={Object.keys(printGrids)}>{count => <option value={count}>{count} 页</option>}</For></select></label>
              <label>缩放<select class="ctl-select" disabled={props.disabled || (props.form.perSheet ?? 1) > 1} value={(props.form.perSheet ?? 1) > 1 ? "fit" : props.form.scaling ?? "fit"} onChange={e => props.onChange({ scaling: e.currentTarget.value === "none" ? "none" : "fit" })}><option value="fit">适合纸张</option><option value="none">原尺寸</option></select></label>
              <label>页码范围<input disabled={props.disabled} placeholder="全部，例如 1,3-5" value={props.form.pageRange ?? ""} onInput={e => props.onChange({ pageRange: e.currentTarget.value })} /></label>
            </div>
          </Show>
          <Show when={duplexValue() && printCaps()?.duplexEdges?.length}>
            <div class="ctl-row">
              <label class="ctl-row-label" for="ctl-print-edge">双面翻转</label>
              <div class="ctl-row-ctrl ctl-row-ctrl--wide ctl-row-ctrl--fill">
                <select id="ctl-print-edge" class="ctl-select" disabled={props.disabled} value={printCaps()?.duplexEdges?.includes(props.form.duplexEdge ?? "longEdge") ? props.form.duplexEdge ?? "longEdge" : printCaps()?.duplexEdges?.[0]} onChange={e => props.onChange({duplexEdge:e.currentTarget.value === "shortEdge" ? "shortEdge" : "longEdge"})}>
                  <For each={printCaps()?.duplexEdges}>{edge => <option value={edge}>{edge === "shortEdge" ? "短边翻转" : "长边翻转"}</option>}</For>
                </select>
              </div>
            </div>
          </Show>
          <Show when={!duplexValue() || !printCaps()?.duplexEdges?.length}>
            <p class="ctl-field-note">选择双面后可设置翻转边。</p>
          </Show>
        </div>
      </details>
      </Show>

      <Show when={printCaps()?.offsetMm?.max !== 0 && (!props.office || props.form.overprint || printCaps()?.offsetMm)}>
      <details class="ctl-fold ctl-calibrate">
        <summary>
          <span>套印校准</span>
          <Show when={clampOffset(props.form.offsetX) !== 0 || clampOffset(props.form.offsetY) !== 0}>
            <span class="ctl-calibrate-chip">已生效 X {clampOffset(props.form.offsetX)} / Y {clampOffset(props.form.offsetY)} mm</span>
          </Show>
        </summary>
        <div class="ctl-fold-body">
          <p class="ctl-field-note">原尺寸套印时，请核对原卷顺序和进纸方向。向右、向下为正，每次微调 0.1 mm，换文件或纸路后归零。</p>
          <div class="ctl-offset-row">
            <OffsetStepper
              id="ctl-off-x"
              label="水平"
              value={props.form.offsetX}
              disabled={props.disabled}
              decreaseLabel="水平减少 0.1 毫米"
              increaseLabel="水平增加 0.1 毫米"
              onChange={value => props.onChange({ offsetX: value })}
            />
            <OffsetStepper
              id="ctl-off-y"
              label="垂直"
              value={props.form.offsetY}
              disabled={props.disabled}
              decreaseLabel="垂直减少 0.1 毫米"
              increaseLabel="垂直增加 0.1 毫米"
              onChange={value => props.onChange({ offsetY: value })}
            />
          </div>
          <div class="ctl-calibrate-actions" role="group" aria-label="校准保存">
            <button type="button" class="ctl-quiet" disabled={props.disabled || saving() || !actualSize() || !validMedia(props.form, props.c.capabilities())} onClick={() => void calibrate("read")}>读取并应用</button>
            <button type="button" class="ctl-quiet" disabled={props.disabled || saving() || !actualSize() || !validMedia(props.form, props.c.capabilities())} onClick={() => void calibrate("save")}>保存</button>
            <button type="button" class="ctl-quiet" disabled={props.disabled || saving()} onClick={() => props.onChange({offsetX:0, offsetY:0})}>归零</button>
          </div>
          <div class="ctl-calibrate-danger" role="group" aria-label="删除校准">
            <button type="button" class="ctl-quiet ctl-quiet--danger" disabled={props.disabled || saving() || !actualSize() || !validMedia(props.form, props.c.capabilities())} onClick={() => void calibrate("delete")}>删除已保存偏移</button>
          </div>
          <p class="ctl-field-note" role="status">{notice() || (actualSize() ? "按打印机、纸盒、纸型和翻边保存。" : "请先选择原尺寸，再管理校准值。")}</p>
        </div>
      </details>
      </Show>
    </div>
  );
};
