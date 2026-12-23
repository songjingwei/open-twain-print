import { createEffect, createSignal, For, Show, type Component } from "solid-js";
import type { MockScanScenario, ScanOptions } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { capabilitiesSignature, protocolLabel } from "../lib/labels";
import {
  clampMockFaultPage,
  declaredMockScenarios,
  mockScanScenarioHint,
  mockScanScenarioLabel,
  shouldShowMockFaultPage,
} from "../lib/mockScenarios";
import {
  resolvedScanFixedOptions,
  scanSubmitBlockedReason,
  supportsJpegScan,
} from "../lib/deviceOptions";
import { pickOption } from "../lib/selectValue";

export type ScanFormState = {
  dpi: number;
  colorMode: ScanOptions["colorMode"];
  mockPages: number;
  jpegQuality: number;
  mockScenario: MockScanScenario | "";
  mockFaultPage: number;
};

export const ScanPanel: Component<{
  c: ConsoleStore;
  disabled: boolean;
  form: ScanFormState;
  onChange: (patch: Partial<ScanFormState>) => void;
}> = (props) => {
  const [maxPages, setMaxPages] = createSignal(50);
  const [dpiChoices, setDpiChoices] = createSignal<number[]>([150, 300]);
  const [colorChoices, setColorChoices] = createSignal<
    ("grayscale" | "color")[]
  >(["grayscale", "color"]);

  const isMockDevice = () => props.c.device()?.mock === true;
  const scenarioChoices = () =>
    isMockDevice()
      ? declaredMockScenarios(props.c.capabilities()?.mockScanScenarios)
      : null;
  const showMockPages = () => isMockDevice();
  const showScenario = () => scenarioChoices() !== null;

  let lastCapSig = "";
  let lastDeviceId = "";
  createEffect(() => {
    const caps = props.c.capabilities();
    const dev = props.c.device();
    const deviceId = dev?.deviceId ?? "";
    if (!caps || props.c.mode() !== "scan") return;
    const sig = capabilitiesSignature(caps);
    setDpiChoices(caps.dpi);
    setColorChoices(caps.colorModes as ("grayscale" | "color")[]);
    setMaxPages(caps.maxPages);
    if (sig !== lastCapSig || deviceId !== lastDeviceId) {
      lastCapSig = sig;
      lastDeviceId = deviceId;
      const choices = declaredMockScenarios(caps.mockScanScenarios);
      const pages = Math.min(
        caps.maxPages,
        Math.max(1, props.form.mockPages || 3),
      );
      const scenarioOk =
        choices &&
        props.form.mockScenario &&
        choices.includes(props.form.mockScenario)
          ? props.form.mockScenario
          : "";
      props.onChange({
        dpi: pickOption(props.form.dpi, caps.dpi, 300),
        colorMode: pickOption(
          props.form.colorMode as "grayscale" | "color",
          caps.colorModes as ("grayscale" | "color")[],
          "grayscale",
        ),
        mockPages: pages,
        mockScenario: dev?.mock === true ? scenarioOk : "",
        mockFaultPage: clampMockFaultPage(props.form.mockFaultPage, pages),
      });
    }
  });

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

  const fixedSummary = () => {
    const caps = props.c.capabilities();
    if (!caps) return null;
    const fixed = resolvedScanFixedOptions(caps);
    return fixed;
  };

  const scanBlockReason = () =>
    scanSubmitBlockedReason(props.c.capabilities());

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
            <For each={dpiChoices()}>
              {(v) => (
                <button
                  type="button"
                  class={`ctl-opt ${props.form.dpi === v ? "ctl-opt--on" : ""}`}
                  disabled={props.disabled}
                  role="radio"
                  aria-checked={props.form.dpi === v}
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
            <button
              type="button"
              class={`ctl-opt ${props.form.colorMode === "grayscale" ? "ctl-opt--on" : ""}`}
              disabled={
                props.disabled || !colorChoices().includes("grayscale")
              }
              role="radio"
              aria-checked={props.form.colorMode === "grayscale"}
              onClick={() => props.onChange({ colorMode: "grayscale" })}
            >
              灰度
            </button>
            <button
              type="button"
              class={`ctl-opt ${props.form.colorMode === "color" ? "ctl-opt--on" : ""}`}
              disabled={props.disabled || !colorChoices().includes("color")}
              role="radio"
              aria-checked={props.form.colorMode === "color"}
              onClick={() => props.onChange({ colorMode: "color" })}
            >
              彩色
            </button>
          </div>
        </div>

        <Show when={showMockPages()}>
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

        <Show when={showScenario()}>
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

        <Show when={fixedSummary()}>
          {(fixed) => (
            <p class="ctl-summary-line" aria-label="固定扫描参数">
              <strong>{fixed().pageSizeName}</strong> ·{" "}
              {protocolLabel(fixed().paperSource)} · <strong>JPEG</strong>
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

export function scanOptionsFromForm(
  form: ScanFormState,
  maxPages = 50,
  ctx?: {
    mockDevice: boolean;
    mockScanScenarios?: string[];
    caps: import("../hooks/useConsole").Capabilities | null;
  },
): ScanOptions | null {
  if (!ctx?.caps || scanSubmitBlockedReason(ctx.caps)) {
    return null;
  }
  const fixed = resolvedScanFixedOptions(ctx.caps);
  const cap = Math.min(50, Math.max(1, maxPages));
  const pages = Math.min(cap, Math.max(1, Math.floor(form.mockPages) || 1));
  const quality = Math.min(100, Math.max(1, Math.floor(form.jpegQuality) || 85));
  const base: ScanOptions = {
    dpi: form.dpi,
    colorMode: form.colorMode,
    paperSource: fixed.paperSource,
    pageSize: { name: fixed.pageSizeName },
    format: fixed.format,
    jpegQuality: quality,
  };
  if (!ctx?.mockDevice) return base;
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
