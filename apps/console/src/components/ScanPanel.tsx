import { createEffect, createSignal, For, Show, type Component } from "solid-js";
import type { ScanOptions } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { capabilitiesSignature } from "../lib/labels";
import { pickOption } from "../lib/selectValue";

export type ScanFormState = {
  dpi: number;
  colorMode: ScanOptions["colorMode"];
  mockPages: number;
  jpegQuality: number;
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

  let lastCapSig = "";
  createEffect(() => {
    const caps = props.c.capabilities();
    if (!caps) return;
    const sig = capabilitiesSignature(caps);
    setDpiChoices(caps.dpi);
    setColorChoices(caps.colorModes as ("grayscale" | "color")[]);
    setMaxPages(caps.maxPages);
    if (sig !== lastCapSig) {
      lastCapSig = sig;
      props.onChange({
        dpi: pickOption(props.form.dpi, caps.dpi, 300),
        colorMode: pickOption(
          props.form.colorMode as "grayscale" | "color",
          caps.colorModes as ("grayscale" | "color")[],
          "grayscale",
        ),
        mockPages: Math.min(
          caps.maxPages,
          Math.max(1, props.form.mockPages || 3),
        ),
      });
    }
  });

  const clampPages = (n: number) =>
    Math.min(maxPages(), Math.max(1, Math.floor(n) || 1));

  const clampQuality = (n: number) =>
    Math.min(100, Math.max(1, Math.floor(n) || 1));

  const setPages = (n: number) =>
    props.onChange({ mockPages: clampPages(n) });

  return (
    <div class="ctl-scan">
      <Show
        when={props.c.capabilities()}
        fallback={<p class="ctl-hint">请先刷新设备后再配置扫描。</p>}
      >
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

        <div class="ctl-row">
          <label class="ctl-row-label" for="ctl-scan-pages">
            页数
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

        <p class="ctl-summary-line" aria-label="固定扫描参数">
          <strong>A4</strong> · 自动进纸器 · <strong>JPEG</strong>
        </p>

        <details class="ctl-advanced">
          <summary>高级选项</summary>
          <div class="ctl-advanced-body">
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
          </div>
        </details>
      </Show>
    </div>
  );
};

export function scanOptionsFromForm(
  form: ScanFormState,
  maxPages = 50,
): ScanOptions {
  const cap = Math.min(50, Math.max(1, maxPages));
  const pages = Math.min(cap, Math.max(1, Math.floor(form.mockPages) || 1));
  const quality = Math.min(100, Math.max(1, Math.floor(form.jpegQuality) || 85));
  return {
    dpi: form.dpi,
    colorMode: form.colorMode,
    paperSource: "feeder",
    pageSize: { name: "A4" },
    format: "jpeg",
    jpegQuality: quality,
    mockPages: pages,
  };
}
