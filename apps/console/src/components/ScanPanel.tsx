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
  scanChoices,
  scanSubmitBlockedReason,
  supportsJpegScan,
} from "../lib/deviceOptions";
import { pickOption } from "../lib/selectValue";

export type ScanFormState = {
  dpi: number;
  colorMode: ConsoleScanOptions["colorMode"];
  paperSource?: string;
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

  const scanBlockReason = () => scanSubmitBlockedReason(caps(), isMockDevice(), props.form.paperSource);

  return (
    <div class="ctl-scan">
      <Show
        when={props.c.capabilities()}
        fallback={<p class="ctl-hint">请先刷新设备后再配置扫描。</p>}
      >
        <Show when={scanBlockReason()}>
          {(reason) => (
            <p class="ctl-err" role="alert">
              {reason()}
            </p>
          )}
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

        <Show when={!isMockDevice()}>
          <div class="ctl-row">
            <span class="ctl-row-label" id="ctl-scan-source-label">进纸方式</span>
            <div class="ctl-row-ctrl" role="radiogroup" aria-labelledby="ctl-scan-source-label">
              <For each={choices()?.paperSources}>
                {(value) => (
                  <button
                    type="button"
                    class={`ctl-opt ${selected()?.paperSource === value ? "ctl-opt--on" : ""}`}
                    disabled={props.disabled}
                    role="radio"
                    aria-checked={selected()?.paperSource === value}
                    onClick={() => props.onChange({ paperSource: value })}
                  >
                    {protocolLabel(value)}
                  </button>
                )}
              </For>
            </div>
          </div>
        </Show>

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

        <Show when={!scanBlockReason() && selected()}>
          {(fields) => (
            <p class="ctl-summary-line" aria-label="扫描页尺寸与格式">
              <strong>{fields().pageSize.name}</strong>
              <Show when={isMockDevice()}> · {protocolLabel(fields().paperSource)}</Show>
              {" · "}<strong>JPEG</strong>
            </p>
          )}
        </Show>

        <details class="ctl-advanced">
          <summary>高级选项</summary>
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

function selectedScanFields(form: ScanFormState, choices: ReturnType<typeof scanChoices>) {
  return {
    dpi: pickOption(form.dpi, choices.dpi, 300),
    colorMode: pickOption(form.colorMode ?? "grayscale", choices.colorModes, "grayscale"),
    paperSource: choices.paperSource,
    pageSize: { name: choices.pageSizes[0] ?? "" },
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
