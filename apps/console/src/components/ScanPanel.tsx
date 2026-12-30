import { createEffect, createMemo, For, on, Show, type Component } from "solid-js";
import type { ConsoleStore } from "../hooks/useConsole";
import { protocolLabel } from "../lib/labels";
import {
  clampMockFaultPage,
  declaredMockScenarios,
  mockScanScenarioHint,
  mockScanScenarioLabel,
  shouldShowMockFaultPage,
  type ConsoleScanOptions,
  type MockScanScenario,
} from "../lib/mockScenarios";
import {
  scanChoices, fitsRange,
  scanSubmitBlockedReason,
  supportsJpegScan,
} from "../lib/deviceOptions";
import { PresetBar, type PresetValues } from "./PresetBar";
import { pickOption } from "../lib/selectValue";

export type ScanFormState = {
  dpi: number;
  colorMode: ConsoleScanOptions["colorMode"];
  paperSource?: string;
  paper?: string;
  width?: number;
  height?: number;
  pageLimit?: number;
  brightness?: number;
  contrast?: number;
  autoDeskew?: boolean;
  autoCrop?: boolean;
  skipBlankPages?: boolean;
  mockPages: number;
  jpegQuality: number;
  mockScenario: MockScanScenario | "";
  mockFaultPage: number;
};

export const ScanPanel: Component<{
  c: ConsoleStore;
  office?: boolean;
  disabled: boolean;
  form: ScanFormState;
  onChange: (patch: Partial<ScanFormState>) => void;
}> = (props) => {
  const isMockDevice = () => props.c.device()?.mock === true;
  const caps = () => props.c.capabilities();
  const maxPages = () => Math.min(50, caps()?.maxPages ?? 50);
  const choices = createMemo(() => {
    const capabilities = caps();
    return capabilities && scanChoices(capabilities, isMockDevice(), props.form.paperSource);
  });
  const selected = createMemo(() => {
    const available = choices();
    return available && selectedScanFields(props.form, available);
  });
  const scenarioChoices = () =>
    !props.office && isMockDevice() ? declaredMockScenarios(caps()?.mockScanScenarios) : null;

  createEffect(on([caps, () => props.c.device(), () => props.c.mode()], () => {
    if (!caps() || !isMockDevice() || props.c.mode() !== "scan") return;
    const pages = Math.min(maxPages(), Math.max(1, props.form.mockPages || 3));
    const scenario = props.form.mockScenario;
    props.onChange({
      mockPages: pages,
      mockScenario: scenarioChoices()?.includes(scenario) ? scenario : "",
      mockFaultPage: clampMockFaultPage(props.form.mockFaultPage, pages),
    });
  }));

  createEffect(() => {
    const pages = props.form.mockPages;
    if (shouldShowMockFaultPage(props.form.mockScenario)) {
      const clamped = clampMockFaultPage(props.form.mockFaultPage, pages);
      if (clamped !== props.form.mockFaultPage) {
        props.onChange({ mockFaultPage: clamped });
      }
    }
  });

  const clampPages = (n: number) =>
    Math.min(maxPages(), Math.max(1, Math.floor(n) || 1));

  const clampQuality = (n: number) =>
    Math.min(100, Math.max(1, Math.floor(n) || 1));

  const setPages = (n: number) =>
    props.onChange({ mockPages: clampPages(n) });

  function capturePreset(): PresetValues | undefined {
    const o = scanOptionsFromForm(props.form, caps()?.maxPages, {caps:caps(), mockDevice:isMockDevice()});
    if (!o || !o.pageSize || typeof o.pageSize === "string") return;
    const {paperSource, dpi, colorMode, jpegQuality, pageLimit, brightness, contrast, autoDeskew, autoCrop, skipBlankPages} = o;
    const size = "widthMm" in o.pageSize ? {widthMm:o.pageSize.widthMm, heightMm:o.pageSize.heightMm} : {pageSize:o.pageSize.name};
    return {...size, paperSource, dpi, colorMode, jpegQuality, pageLimit, brightness, contrast, autoDeskew, autoCrop, skipBlankPages};
  }
  function applyPreset(p: PresetValues) {
    const c = caps();
    if (!c || scanSubmitBlockedReason(c, isMockDevice(), p.paperSource)) return false;
    const a = scanChoices(c, isMockDevice(), p.paperSource);
    const i = a.ranges.findIndex(r => fitsRange(r, p.widthMm!, p.heightMm!));
    const s = c.scanControls;
    if (a.paperSource !== p.paperSource || !a.dpi.includes(p.dpi!) || !a.colorModes.includes(p.colorMode!) ||
        (p.pageSize ? !a.pageSizes.includes(p.pageSize) : i < 0) ||
        (p.pageLimit && (!s || p.pageLimit > s.pageLimit.max)) || (p.brightness && !s?.brightness) ||
        (p.contrast && !s?.contrast) || (p.autoCrop && !s?.autoCrop) || (p.autoDeskew && !s?.autoDeskew) ||
        (p.skipBlankPages && !s?.skipBlankPages)) return false;
    props.onChange({paper:p.pageSize ?? `custom:${i}`, paperSource:p.paperSource, dpi:p.dpi!, colorMode:p.colorMode,
      jpegQuality:p.jpegQuality!, width:p.widthMm, height:p.heightMm, pageLimit:p.pageLimit ?? 0,
      brightness:p.brightness ?? 0, contrast:p.contrast ?? 0, autoDeskew:!!p.autoDeskew,
      autoCrop:!!p.autoCrop, skipBlankPages:!!p.skipBlankPages});
    return true;
  }
  const controls = () => caps()?.scanControls;
  const sizeKey = () => choices() && selectedSize(props.form, choices()!);
  const range = () => choices()?.ranges[Number(sizeKey()?.split(":")[1])];
  const scanBlockReason = () => scanSubmitBlockedReason(caps(), isMockDevice(), props.form.paperSource);

  return (
    <div class="ctl-scan">
      <Show
        when={props.c.capabilities()}
        fallback={<p class="ctl-hint">请先刷新设备后再配置扫描。</p>}
      >
        <PresetBar kind="scan" office={props.office} disabled={props.disabled} capture={capturePreset} apply={applyPreset}/>
        <Show when={scanBlockReason()}>
          {(reason) => (
            <p class="ctl-err" role="alert">
              {reason()}
            </p>
          )}
        </Show>
        <Show when={!isMockDevice() || (choices()?.paperSources.length ?? 0) > 1}>
          <div class="ctl-row">
            <span class="ctl-row-label" id="ctl-scan-source-label">进纸方式</span>
            <div class="ctl-row-ctrl" role="radiogroup" aria-labelledby="ctl-scan-source-label">
              <For each={choices()?.paperSources}>{value => (
                <button type="button" role="radio" disabled={props.disabled}
                  class={`ctl-opt ${selected()?.paperSource === value ? "ctl-opt--on" : ""}`}
                  aria-checked={selected()?.paperSource === value}
                  aria-label={protocolLabel(value)}
                  onClick={() => props.onChange({ paperSource: value, paper: undefined, width: undefined, height: undefined })}>
                  {value === "feeder" && props.office ? "单面进纸" : protocolLabel(value)}
                </button>
              )}</For>
            </div>
          </div>
        </Show>
        <Show when={props.office && selected()?.paperSource === "flatbed" && !isMockDevice()}>
          <p class="ctl-field-note">平板扫描读取玻璃面。即使没有放置原稿，也可能返回一张空白图像。</p>
        </Show>
        <div class="ctl-row">
          <span class="ctl-row-label" id="ctl-scan-dpi-label">
            分辨率
          </span>
          <div
            class="ctl-row-ctrl"
            role="radiogroup"
            aria-labelledby="ctl-scan-dpi-label"
          >
            <For each={choices()?.dpi}>
              {(v) => (
                <button
                  type="button"
                  class={`ctl-opt ${selected()?.dpi === v ? "ctl-opt--on" : ""}`}
                  disabled={props.disabled}
                  role="radio"
                  aria-checked={selected()?.dpi === v}
                  onClick={() => props.onChange({ dpi: v })}
                >
                  {v} DPI
                </button>
              )}
            </For>
          </div>
        </div>

        <div class="ctl-row">
          <span class="ctl-row-label" id="ctl-scan-color-label">
            色彩
          </span>
          <div
            class="ctl-row-ctrl"
            role="radiogroup"
            aria-labelledby="ctl-scan-color-label"
          >
            <For each={choices()?.colorModes}>
              {(value) => (
                <button
                  type="button"
                  class={`ctl-opt ${selected()?.colorMode === value ? "ctl-opt--on" : ""}`}
                  disabled={props.disabled}
                  role="radio"
                  aria-checked={selected()?.colorMode === value}
                  onClick={() => props.onChange({ colorMode: value })}
                >
                  {protocolLabel(value)}
                </button>
              )}
            </For>
          </div>
        </div>


        <Show when={isMockDevice()}>
        <div class="ctl-row">
          <label class="ctl-row-label" for="ctl-scan-pages">
            模拟页数
          </label>
          <div class="ctl-row-ctrl ctl-row-ctrl--wide">
            <div class="ctl-stepper">
              <button
                type="button"
                class="ctl-stepper-btn"
                disabled={props.disabled || props.form.mockPages <= 1}
                aria-label="减少页数"
                onClick={() => setPages(props.form.mockPages - 1)}
              >
                −
              </button>
              <input
                id="ctl-scan-pages"
                class="ctl-stepper-input"
                type="number"
                min={1}
                max={maxPages()}
                disabled={props.disabled}
                value={props.form.mockPages}
                onInput={(e) => setPages(Number(e.currentTarget.value))}
                onBlur={(e) => setPages(Number(e.currentTarget.value))}
              />
              <button
                type="button"
                class="ctl-stepper-btn"
                disabled={
                  props.disabled || props.form.mockPages >= maxPages()
                }
                aria-label="增加页数"
                onClick={() => setPages(props.form.mockPages + 1)}
              >
                +
              </button>
            </div>
          </div>
        </div>
        </Show>

        <Show when={scenarioChoices()}>
          <div class="ctl-row">
            <span class="ctl-row-label" id="ctl-scan-scenario-label">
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
                      props.onChange({
                        mockScenario: id as MockScanScenario,
                        mockFaultPage: clampMockFaultPage(
                          props.form.mockFaultPage,
                          props.form.mockPages,
                        ),
                      })
                    }
                  >
                    {mockScanScenarioLabel(id)}
                  </button>
                )}
              </For>
            </div>
          </div>
          <Show
            when={mockScanScenarioHint(
              (props.form.mockScenario || "normal") as MockScanScenario,
            )}
          >
            {(hint) => (
              <p class="ctl-scenario-hint" role="note">
                {hint()}
              </p>
            )}
          </Show>
          <Show when={shouldShowMockFaultPage(props.form.mockScenario)}>
            <div class="ctl-row">
              <label class="ctl-row-label" for="ctl-scan-fault-page">
                故障页
              </label>
              <div class="ctl-row-ctrl ctl-row-ctrl--wide">
                <input
                  id="ctl-scan-fault-page"
                  class="ctl-num ctl-num--wide"
                  type="number"
                  min={1}
                  max={props.form.mockPages}
                  disabled={props.disabled}
                  value={props.form.mockFaultPage}
                  onInput={(e) =>
                    props.onChange({
                      mockFaultPage: clampMockFaultPage(
                        Number(e.currentTarget.value),
                        props.form.mockPages,
                      ),
                    })
                  }
                  onBlur={(e) =>
                    props.onChange({
                      mockFaultPage: clampMockFaultPage(
                        Number(e.currentTarget.value),
                        props.form.mockPages,
                      ),
                    })
                  }
                />
              </div>
            </div>
          </Show>
        </Show>

        <fieldset class="paper-settings" disabled={props.disabled}>
          <legend>纸张与批量扫描</legend>
          <label>纸张大小
            <select value={sizeKey() ?? ""} onChange={e => props.onChange({ paper: e.currentTarget.value, width: undefined, height: undefined })}>
              <For each={choices()?.pageSizes}>{name => <option value={name}>{name}</option>}</For>
              <For each={choices()?.ranges}>{(_, i) => <option value={`custom:${i()}`}>自定义尺寸 {i()+1}</option>}</For>
            </select>
          </label>
          <Show when={range()}>{r => <>
            <div class="paper-pair">
              <label>宽（mm）<input type="number" step={r().stepWidthMm ?? "any"} min={r().minWidthMm ?? 0} max={r().maxWidthMm} value={props.form.width ?? 210} onInput={e => props.onChange({width:e.currentTarget.valueAsNumber})}/></label>
              <label>高（mm）<input type="number" step={r().stepHeightMm ?? "any"} min={r().minHeightMm ?? 0} max={r().maxHeightMm} value={props.form.height ?? 297} onInput={e => props.onChange({height:e.currentTarget.valueAsNumber})}/></label>
            </div>
            <small>宽 {r().minWidthMm ?? 0}–{r().maxWidthMm} · 高 {r().minHeightMm ?? 0}–{r().maxHeightMm} mm</small>
            <Show when={!fitsRange(r(), props.form.width ?? 210, props.form.height ?? 297)}><small role="alert">尺寸超出范围或不符合步长（宽 {r().stepWidthMm ?? "不限"}，高 {r().stepHeightMm ?? "不限"}）</small></Show>
          </>}</Show>
          <Show when={controls() && selected()?.paperSource !== "flatbed"}>
            <label>最多保存（面）<input type="number" min="0" max={controls()?.pageLimit.max} value={props.form.pageLimit ?? 0} onInput={e => props.onChange({pageLimit:e.currentTarget.valueAsNumber})}/></label>
            <small>0 表示不限。双面每张计两面，进纸器可能预取后续纸张。</small>
            <Show when={!Number.isInteger(props.form.pageLimit ?? 0) || (props.form.pageLimit ?? 0) < 0 || (props.form.pageLimit ?? 0) > controls()!.pageLimit.max}>
              <small role="alert">请输入 0 至 {controls()!.pageLimit.max} 的整数。</small>
            </Show>
          </Show>
        </fieldset>
        <Show when={!scanBlockReason() && selected()}>
          {(fields) => (
            <p class="ctl-summary-line" aria-label="扫描页尺寸与格式">
              <strong>{fields().pageSize.name ?? `${props.form.width ?? 210} × ${props.form.height ?? 297} mm`}</strong>
              <Show when={isMockDevice()}> · {protocolLabel(fields().paperSource)}</Show>
              {" · "}<strong>JPEG</strong>
            </p>
          )}
        </Show>

        <details class="ctl-advanced">
          <summary>图像处理与 JPEG 质量</summary>
          <Show when={controls()?.brightness}>
            <fieldset class="paper-settings" disabled={props.disabled}>
              <For each={["brightness", "contrast"] as const}>{key => <label>
                {key === "brightness" ? "亮度" : "对比度"} · {props.form[key] ?? 0}
                <input type="range" min={controls()?.[key]?.min} max={controls()?.[key]?.max} step="25" value={props.form[key] ?? 0} onInput={e => props.onChange({[key]:e.currentTarget.valueAsNumber})}/>
              </label>}</For>
              <For each={["autoDeskew", "autoCrop", "skipBlankPages"] as const}>{key => <Show when={controls()?.[key]}>
                <label class="paper-flag"><input type="checkbox" checked={props.form[key] ?? false} onChange={e => props.onChange({[key]:e.currentTarget.checked})}/>
                  {{autoDeskew:"自动纠偏",autoCrop:"自动裁切",skipBlankPages:"跳过空白页"}[key]}</label>
              </Show>}</For>
              <small>原卷套印建议关闭这三项，以保留坐标和页序。</small>
            </fieldset>
          </Show>
          <div class="ctl-advanced-body">
            <Show when={supportsJpegScan(props.c.capabilities()!.formats)}>
            <label class="ctl-inline-label" for="ctl-scan-quality">
              JPEG 质量（1–100）
            </label>
            <input
              id="ctl-scan-quality"
              class="ctl-num"
              type="number"
              min={1}
              max={100}
              disabled={props.disabled}
              value={props.form.jpegQuality}
              onInput={(e) =>
                props.onChange({
                  jpegQuality: clampQuality(Number(e.currentTarget.value)),
                })
              }
              onBlur={(e) =>
                props.onChange({
                  jpegQuality: clampQuality(Number(e.currentTarget.value)),
                })
              }
            />
            </Show>
          </div>
        </details>
      </Show>
    </div>
  );
};

function selectedSize(form: ScanFormState, choices: ReturnType<typeof scanChoices>) {
  if (form.paper && (choices.pageSizes.includes(form.paper) || choices.ranges.some((_, i) => form.paper === `custom:${i}`))) return form.paper;
  return choices.pageSizes.includes("A4") ? "A4" : choices.pageSizes[0] ?? "custom:0";
}

function selectedScanFields(form: ScanFormState, choices: ReturnType<typeof scanChoices>) {
  const key = selectedSize(form, choices);
  return {
    dpi: pickOption(form.dpi, choices.dpi, 300),
    colorMode: pickOption(form.colorMode ?? "grayscale", choices.colorModes, "grayscale"),
    paperSource: choices.paperSource,
    pageSize: key.startsWith("custom:") ? { widthMm: form.width ?? 210, heightMm: form.height ?? 297 } : { name: key },
  };
}

export function scanOptionsFromForm(
  form: ScanFormState,
  maxPages = 50,
  ctx?: {
    mockDevice: boolean;
    mockScanScenarios?: string[];
    caps: import("../hooks/useConsole").Capabilities | null;
  },
): ConsoleScanOptions | null {
  if (!ctx?.caps || scanSubmitBlockedReason(ctx.caps, ctx.mockDevice, form.paperSource)) return null;
  const quality = Math.min(100, Math.max(1, Math.floor(form.jpegQuality) || 85));
  const base: ConsoleScanOptions = {
    ...selectedScanFields(form, scanChoices(ctx.caps, ctx.mockDevice, form.paperSource)),
    format: "jpeg",
    jpegQuality: quality,
  };
  const choices = scanChoices(ctx.caps, ctx.mockDevice, form.paperSource);
  const range = choices.ranges[Number(selectedSize(form, choices).split(":")[1])];
  if (range && !fitsRange(range, form.width ?? 210, form.height ?? 297)) return null;
  const controls = ctx.caps.scanControls;
  if (controls && base.paperSource !== "flatbed" && form.pageLimit !== undefined && form.pageLimit !== 0) {
    if (!Number.isInteger(form.pageLimit) || form.pageLimit < controls.pageLimit.min || form.pageLimit > controls.pageLimit.max) return null;
    base.pageLimit = form.pageLimit;
  }
  if (controls?.brightness && form.brightness) base.brightness = form.brightness;
  if (controls?.contrast && form.contrast) base.contrast = form.contrast;
  if (controls?.autoDeskew && form.autoDeskew) base.autoDeskew = true;
  if (controls?.autoCrop && form.autoCrop) base.autoCrop = true;
  if (controls?.skipBlankPages && form.skipBlankPages) base.skipBlankPages = true;
  if (!ctx.mockDevice) return base;
  const cap = Math.min(50, Math.max(1, maxPages));
  const pages = Math.min(cap, Math.max(1, Math.floor(form.mockPages) || 1));
  base.mockPages = pages;
  const scenarios = declaredMockScenarios(ctx.mockScanScenarios);
  const scenario = form.mockScenario || "normal";
  if (scenarios && scenario !== "normal") {
    if (scenarios.includes(scenario)) {
      base.mockScenario = scenario;
      if (shouldShowMockFaultPage(scenario)) {
        base.mockFaultPage = clampMockFaultPage(form.mockFaultPage, pages);
      }
    }
  }
  return base;
}
