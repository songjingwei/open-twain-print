import { createEffect, createSignal, For, onCleanup, Show, type Component } from "solid-js";
import type { PrintOffsetMm } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { resolvedPrintPaperTray } from "../lib/deviceOptions";
import { protocolLabel } from "../lib/labels";
import {
  declaredMockScenarios,
  mockPrintScenarioHint,
  mockPrintScenarioLabel,
  type ConsolePrintOptions,
  type MockPrintScenario,
} from "../lib/mockScenarios";
import { pdfPrecheck, validatePdfFile } from "../lib/pdfFile";
import { formatUserError } from "../lib/errors";
import { A4 } from "../lib/overlayGeometry";

export type PrintFormState = {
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
    mediaSize: { ...A4 },
    scaling: "none",
    offsetMm: printOffsetFromForm(form),
    copies: clampCopies(form.copies, printCaps?.copies),
    duplex: pickBoolean(form.duplex, printCaps?.duplex, false),
    color: pickBoolean(form.color, printCaps?.color, printCaps?.color?.includes(true) ?? true),
  };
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
  const formatTray = (id: string) => id === "default" ? "驱动默认" : protocolLabel(id);
  const trayLabel = () => formatTray(trayId());

  const scenarioChoices = () =>
    !props.office && props.c.device()?.mock === true
      ? declaredMockScenarios(props.c.capabilities()?.mockPrintScenarios)
      : null;

  const printCaps = () => props.c.capabilities()?.printOptions;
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
              A4 原尺寸、单面{colorChoices().includes(true) === false ? "黑白" : "彩色"}，纸盒 {trayLabel()}。偏移 ±10 mm。
            </>
          }
        >
          A4 原尺寸。按打印机能力选择份数、色彩、单双面和纸盒。不会自动提交。
          <Show when={props.c.device()?.mock}>
            {" "}当前为模拟打印，不会实际出纸。
          </Show>
        </Show>
        <Show when={props.c.device()?.mock === false && !props.c.device()?.discoveryOnly}>
          {" "}仅支持 1–50 页竖版 A4。任务完成表示系统已接收，请核对实际出纸。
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

      <Show when={trayChoices().length > 1}>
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
        </div>
      </Show>

      <Show when={!props.office}>
      <div class="ctl-field">
        <span class="ctl-label">套印偏移 (mm)</span>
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
      </div>
      </Show>
    </div>
  );
};
