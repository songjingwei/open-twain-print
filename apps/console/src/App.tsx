import { createEffect, createSignal, For, onCleanup, Show } from "solid-js";
import type { Component } from "solid-js";
import type { Device } from "@open-twain-print/sdk";
import { useConsole, type ConsoleStore } from "./hooks/useConsole";
import { StatusBar } from "./components/StatusBar";
import { ControlPanel } from "./components/ControlPanel";
import { PagePreview } from "./components/PagePreview";
import { JobHistory } from "./components/JobHistory";
import { Office } from "./components/Office";
import { printMedia, printOffsetFromForm, type PrintFormState } from "./components/PrintPanel";
import { requiresExplicitScannerSelection } from "./lib/deviceOptions";
import { connectionTypeLabel, protocolLabel } from "./lib/labels";
import { DeviceTelemetryPanel } from "./components/DeviceTelemetry";
import "./shell.css";

const deviceGroups = [
  { label: "模拟设备", includes: (dev: Device) => dev.mock === true && !dev.discoveryOnly },
  { label: "设备", includes: (dev: Device) => !dev.mock && !dev.discoveryOnly },
  { label: "发现的队列（仅查看）", includes: (dev: Device) => dev.discoveryOnly === true },
];

function BrandMark() {
  return (
    <svg
      class="otp-brandMark"
      viewBox="0 0 36 36"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
      aria-hidden="true"
    >
      <rect width="36" height="36" rx="10" fill="#255DDD" />
      <rect x="8" y="8" width="20" height="20" rx="3" stroke="#fff" stroke-width="2" />
      <path
        d="M11 24h14M11 19h14M11 14h9"
        stroke="#fff"
        stroke-width="1.6"
        stroke-linecap="round"
      />
      <circle cx="25" cy="13" r="2.2" fill="#A8C4FF" />
    </svg>
  );
}

function DeviceMfpIllustration() {
  return (
    <svg
      class="otp-deviceArt"
      viewBox="0 0 64 64"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
      aria-hidden="true"
    >
      <defs>
        <linearGradient id="otp-mfp-body" x1="12" y1="8" x2="52" y2="56">
          <stop offset="0" stop-color="#f8fafc" />
          <stop offset="1" stop-color="#dce4f0" />
        </linearGradient>
        <linearGradient id="otp-mfp-top" x1="16" y1="6" x2="48" y2="22">
          <stop offset="0" stop-color="#6b95e8" />
          <stop offset="1" stop-color="#255ddd" />
        </linearGradient>
      </defs>
      <ellipse cx="32" cy="58" rx="22" ry="4" fill="#233454" fill-opacity="0.08" />
      <rect
        x="10"
        y="18"
        width="44"
        height="34"
        rx="5"
        fill="url(#otp-mfp-body)"
        stroke="#c5d0e0"
        stroke-width="1"
      />
      <rect
        x="14"
        y="8"
        width="36"
        height="14"
        rx="3"
        fill="url(#otp-mfp-top)"
      />
      <rect x="18" y="11" width="28" height="8" rx="2" fill="#edf3ff" fill-opacity="0.35" />
      <rect x="16" y="26" width="18" height="22" rx="2" fill="#fff" stroke="#c8d4e6" />
      <path
        d="M19 31h12M19 35h12M19 39h8"
        stroke="#94a8c4"
        stroke-width="1.2"
        stroke-linecap="round"
      />
      <rect x="38" y="28" width="12" height="18" rx="2" fill="#e8eef8" stroke="#b8c6dc" />
      <circle cx="44" cy="37" r="2.5" fill="#255ddd" />
      <rect x="40" y="42" width="8" height="2" rx="1" fill="#9eb0cc" />
      <path
        d="M22 52h20"
        stroke="#b0bdd2"
        stroke-width="2"
        stroke-linecap="round"
      />
      <rect x="26" y="50" width="12" height="3" rx="1" fill="#fff" stroke="#c5d0e0" />
    </svg>
  );
}

function RefreshGlyph() {
  return (
    <svg
      class="otp-deviceRefreshIcon"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
    >
      <path d="M20 12a8 8 0 1 1-2.3-5.6" />
      <path d="M20 4v6h-6" />
    </svg>
  );
}

export function isDebugConsole(): boolean {
  if (typeof location === "undefined") return false;
  return location.hash.replace(/^#\/?/, "") === "console";
}

const AppShell: Component<{ c: ConsoleStore }> = (props) => {
  const { mode, setMode } = props.c;
  const [pdf, setPdf] = createSignal<File | null>(null);
  const [printForm, setPrintForm] = createSignal<PrintFormState>({ offsetX: 0, offsetY: 0, mockScenario: "" });
  const [consoleRefreshing, setConsoleRefreshing] = createSignal(false);
  let previewAnchor: HTMLDivElement | undefined;

  const devicesBusy = () => props.c.refreshingDevices() || consoleRefreshing();

  const refreshDevicesOnly = () => void props.c.refreshDevices();

  const refreshConsoleAll = async () => {
    if (devicesBusy()) return;
    setConsoleRefreshing(true);
    try {
      await props.c.refreshService();
      await Promise.all([props.c.refreshDevices(), props.c.refreshJobLists()]);
    } finally {
      setConsoleRefreshing(false);
    }
  };

  const scrollToPreview = () => {
    previewAnchor?.scrollIntoView({ behavior: "smooth", block: "nearest" });
  };

  return (
    <div class="otp-app">
      <div class="otp-topbarWrap">
        <header class="otp-topbar">
          <div class="otp-topbarInner">
            <div class="otp-brand">
              <BrandMark />
              <div class="otp-brandTitle">
                <span class="otp-productName">OpenTwainPrint</span>
                <span class="otp-brandSep" aria-hidden="true">
                  |
                </span>
                <span class="otp-pageLabel">设备控制台</span>
              </div>
            </div>
            <StatusBar
              serviceOk={props.c.serviceOk()}
              serviceMode={props.c.serviceMode()}
              appVersion={props.c.appVersion()}
              update={props.c.update()}
              updateBusy={props.c.updateBusy()}
              onCheckUpdate={() => void props.c.checkUpdate()}
              onApplyUpdate={() => void props.c.applyUpdate()}
              wsState={props.c.wsState()}
              device={props.c.liveDevice?.() ?? props.c.device()}
              lastRefreshAt={props.c.lastRefreshAt()}
              onRefreshAll={() => void refreshConsoleAll()}
              refreshBusy={devicesBusy()}
            />
            <a class="otp-officeLink" href="#">
              办公客户端
            </a>
          </div>
        </header>
      </div>

      <div class="otp-shell">
        <section class="otp-deviceStrip" aria-label="当前设备">
          <div class="otp-deviceMain">
            <DeviceMfpIllustration />
            <div class="otp-deviceCopy">
              <div class="otp-deviceTitleRow">
                <h1 class="otp-deviceName">
                  <Show
                    when={props.c.availableDevices().length > 1 || (!props.c.device() && props.c.availableDevices().length > 0)}
                    fallback={props.c.device()?.name ?? "未发现设备"}
                  >
                    <select
                      aria-label={mode() === "scan" ? "选择扫描设备" : "选择打印设备"}
                      disabled={devicesBusy()}
                      onChange={(e) => props.c.selectDevice(e.currentTarget.value)}
                    >
                      <Show when={!props.c.device()}>
                        <option value="" disabled selected>请选择{mode() === "scan" ? "扫描" : "打印"}设备</option>
                      </Show>
                      <For each={deviceGroups}>
                        {(group) => {
                          const options = () => props.c.availableDevices().filter(group.includes);
                          return (
                            <Show when={options().length > 0}>
                              <optgroup label={group.label}>
                                <For each={options()}>
                                  {(dev) => (
                                    <option value={dev.deviceId} selected={props.c.device()?.deviceId === dev.deviceId}>
                                      {dev.name}
                                    </option>
                                  )}
                                </For>
                              </optgroup>
                            </Show>
                          );
                        }}
                      </For>
                    </select>
                  </Show>
                </h1>
                <DeviceTelemetryPanel device={props.c.liveDevice?.() ?? props.c.device()} mode={mode()} />
              </div>
              <Show when={props.c.device()} fallback={
                <p class="otp-deviceHint">
                  {props.c.availableDevices().length ? "请手动选择要使用的扫描仪" : "请刷新以发现可用设备"}
                </p>
              }>
                {(dev) => (
                  <>
                    <Show when={dev().discoveryOnly || dev().mock || (mode() === "scan" && requiresExplicitScannerSelection(dev()))}>
                      <p class="otp-deviceHint">
                        {dev().discoveryOnly ? "仅供查看 · 无法提交作业"
                          : dev().mock ? "模拟设备，不会实际扫描或打印" : mode() === "print" ? "真实打印会出纸，请核对设备和纸张" : "扫描会操作所选的真实设备"}
                      </p>
                    </Show>
                    <dl class="otp-deviceMeta">
                      <Show when={dev().connectionType}>
                        {(value) => <div><dt>连接</dt><dd>{connectionTypeLabel(value())}</dd></div>}
                      </Show>
                      <Show when={dev().protocol}>
                        {(value) => <div><dt>协议</dt><dd>{protocolLabel(value())}</dd></div>}
                      </Show>
                      <Show when={dev().manufacturer}>
                        {(value) => <div><dt>厂商</dt><dd>{value()}</dd></div>}
                      </Show>
                      <Show when={dev().model}>
                        {(value) => <div><dt>型号</dt><dd>{value()}</dd></div>}
                      </Show>
                      <Show when={dev().driverName}>
                        {(value) => <div><dt>驱动</dt><dd>{value()}</dd></div>}
                      </Show>
                    </dl>
                  </>
                )}
              </Show>
            </div>
          </div>
          <button
            type="button"
            class="otp-deviceRefresh"
            disabled={devicesBusy()}
            aria-label={devicesBusy() ? "正在刷新设备" : "刷新设备"}
            onClick={refreshDevicesOnly}
          >
            <span class="otp-deviceRefreshLabel">刷新设备</span>
            <RefreshGlyph />
            <span class="otp-deviceRefreshText" aria-hidden="true">
              {devicesBusy() ? "刷新中…" : "刷新设备"}
            </span>
          </button>
        </section>

        {props.c.error() && (
          <div class="otp-alert" role="alert" aria-live="assertive">
            <span>{props.c.error()}</span>
            <button
              type="button"
              class="otp-alertDismiss"
              onClick={() => props.c.clearError()}
            >
              关闭
            </button>
          </div>
        )}

        <div class="otp-workspace">
          <ControlPanel
            c={props.c}
            mode={mode()}
            onMode={setMode}
            pdf={pdf()}
            onPdf={setPdf}
            printForm={printForm()}
            onPrintChange={(patch) => setPrintForm((prev) => ({ ...prev, ...patch }))}
          />
          <div class="otp-previewAnchor" ref={previewAnchor}>
            <PagePreview c={props.c} mode={mode()} pdf={pdf()} media={printMedia(printForm(), props.c.capabilities())} offsetMm={printOffsetFromForm(printForm())} />
          </div>
        </div>

        <div class="otp-history">
          <JobHistory
            c={props.c}
            onPreview={(id) => {
              setMode("scan");
              props.c.selectScanJob(id);
              scrollToPreview();
            }}
          />
        </div>
      </div>
    </div>
  );
};

export const App: Component = () => {
  const c = useConsole();
  const [debug, setDebug] = createSignal(isDebugConsole());

  createEffect(() => {
    const onHash = () => setDebug(isDebugConsole());
    window.addEventListener("hashchange", onHash);
    onCleanup(() => window.removeEventListener("hashchange", onHash));
  });

  return (
    <Show when={debug()} fallback={<Office c={c} />}>
      <AppShell c={c} />
    </Show>
  );
};
