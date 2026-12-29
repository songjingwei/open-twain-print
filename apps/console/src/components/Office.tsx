import { createSignal, For, Show, type Component } from "solid-js";
import type { Device } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { isActiveStatus, formatJobStatus } from "../lib/jobs";
import { jobProgressLine } from "../lib/deviceStatus";
import { jobStatusDetail } from "../lib/mockScenarios";
import { DeviceTelemetryPanel } from "./DeviceTelemetry";
import { StatusBar } from "./StatusBar";
import { ControlPanel } from "./ControlPanel";
import { PagePreview } from "./PagePreview";
import { JobHistory } from "./JobHistory";
import { printMedia, printOffsetFromForm, type PrintFormState } from "./PrintPanel";
import "./office.css";

type OfficeView = "scan" | "print" | "jobs";

const deviceGroups = [
  { label: "模拟设备", includes: (dev: Device) => dev.mock === true && !dev.discoveryOnly },
  { label: "设备", includes: (dev: Device) => !dev.mock && !dev.discoveryOnly },
  { label: "发现的队列（仅查看）", includes: (dev: Device) => dev.discoveryOnly === true },
];

function BrandMark() {
  return (
    <svg class="ofc-brandMark" viewBox="0 0 36 36" fill="none" xmlns="http://www.w3.org/2000/svg" aria-hidden="true">
      <rect width="36" height="36" rx="10" fill="#255DDD" />
      <rect x="8" y="8" width="20" height="20" rx="3" stroke="#fff" stroke-width="2" />
      <path d="M11 24h14M11 19h14M11 14h9" stroke="#fff" stroke-width="1.6" stroke-linecap="round" />
      <circle cx="25" cy="13" r="2.2" fill="#A8C4FF" />
    </svg>
  );
}

function DeviceArt() {
  return (
    <svg class="ofc-deviceArt" viewBox="0 0 64 64" fill="none" xmlns="http://www.w3.org/2000/svg" aria-hidden="true">
      <ellipse cx="32" cy="58" rx="22" ry="4" fill="#233454" fill-opacity="0.08" />
      <rect x="10" y="18" width="44" height="34" rx="5" fill="#f4f7fb" stroke="#c5d0e0" />
      <rect x="14" y="8" width="36" height="14" rx="3" fill="#255ddd" />
      <rect x="18" y="11" width="28" height="8" rx="2" fill="#edf3ff" fill-opacity="0.35" />
      <rect x="16" y="26" width="18" height="22" rx="2" fill="#fff" stroke="#c8d4e6" />
      <path d="M19 31h12M19 35h12M19 39h8" stroke="#94a8c4" stroke-width="1.2" stroke-linecap="round" />
      <rect x="38" y="28" width="12" height="18" rx="2" fill="#e8eef8" stroke="#b8c6dc" />
      <circle cx="44" cy="37" r="2.5" fill="#255ddd" />
    </svg>
  );
}

function RefreshGlyph() {
  return (
    <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path d="M20 12a8 8 0 1 1-2.3-5.6" />
      <path d="M20 4v6h-6" />
    </svg>
  );
}

function navIcon(view: OfficeView) {
  if (view === "scan") {
    return (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true">
        <path d="M4 7V5a1 1 0 011-1h14a1 1 0 011 1v2M7 21h10M7 17h10" stroke-linecap="round" />
        <rect x="5" y="7" width="14" height="10" rx="1" />
      </svg>
    );
  }
  if (view === "print") {
    return (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true">
        <path d="M7 9V4h10v5" />
        <rect x="5" y="9" width="14" height="9" rx="1" />
        <path d="M7 14h10v7H7z" />
      </svg>
    );
  }
  return (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" aria-hidden="true">
      <path d="M6 6h12v14H6zM9 4h6v2H9zM8 10h8M8 13h5" stroke-linecap="round" />
    </svg>
  );
}

export const Office: Component<{ c: ConsoleStore }> = (props) => {
  const { mode, setMode } = props.c;
  const [jobsOpen, setJobsOpen] = createSignal(false);
  const [pdf, setPdf] = createSignal<File | null>(null);
  const [printForm, setPrintForm] = createSignal<PrintFormState>({
    offsetX: 0,
    offsetY: 0,
    mockScenario: "",
    copies: 1,
    duplex: false,
    color: true,
  });
  const [consoleRefreshing, setConsoleRefreshing] = createSignal(false);
  let previewAnchor: HTMLDivElement | undefined;

  const devicesBusy = () => props.c.refreshingDevices() || consoleRefreshing();
  const view = (): OfficeView => (jobsOpen() ? "jobs" : mode());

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

  const go = (next: OfficeView) => {
    if (next === "jobs") {
      setJobsOpen(true);
      return;
    }
    setJobsOpen(false);
    setMode(next);
  };

  const realCandidates = () =>
    props.c.availableDevices().filter((dev) => !dev.mock && !dev.discoveryOnly);

  const deviceHint = () => {
    const dev = props.c.device();
    const reals = realCandidates();
    if (!dev) {
      if (reals.length) return "请手动选择要使用的设备。发现真实设备时不会自动选中或提交。";
      return props.c.availableDevices().length ? "请手动选择要使用的设备" : "请刷新以发现可用设备";
    }
    if (dev.discoveryOnly) return "仅供查看 · 无法提交作业";
    if (dev.mock) {
      return reals.length
        ? "当前为模拟设备，不会实际扫描或打印。请手选真机，不会自动改用或提交。"
        : "模拟设备，不会实际扫描或打印";
    }
    return mode() === "print" ? "真实打印会出纸，请核对设备和纸张" : "扫描会操作所选的真实设备";
  };

  const hintClass = () => {
    const dev = props.c.device();
    if (dev?.mock && realCandidates().length) return "ofc-deviceHint ofc-deviceHint--warn";
    if (dev?.mock) return "ofc-deviceHint ofc-deviceHint--mock";
    return "ofc-deviceHint";
  };

  const activeJob = () => {
    const scan = props.c.scanJobs().find((job) => isActiveStatus(job.status));
    const print = props.c.printJobs().find((job) => isActiveStatus(job.status));
    if (scan && print) {
      return new Date(scan.createdAt) >= new Date(print.createdAt) ? scan : print;
    }
    return scan ?? print ?? null;
  };

  const progressText = () => {
    const busy = props.c.busy();
    if (busy === "scan") return "正在提交扫描…";
    if (busy === "print") return "正在提交打印…";
    if (busy === "pages") return "正在加载扫描页…";
    const job = activeJob();
    if (!job) return "";
    const kind = props.c.scanJobs().some((item) => item.jobId === job.jobId) ? "扫描" : "打印";
    return [`${kind}${formatJobStatus(job.status)}`, jobProgressLine(job), jobStatusDetail(job)]
      .filter(Boolean).join(" · ");
  };

  return (
    <div class="ofc-app">
      <div class="ofc-top">
        <div class="ofc-topInner">
          <div class="ofc-topRow">
            <div class="ofc-brand">
              <BrandMark />
              <div class="ofc-brandCopy">
                <span class="ofc-product">OpenTwainPrint</span>
                <span class="ofc-subtitle">办公客户端</span>
              </div>
            </div>
            <div class="ofc-topActions">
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
              <a class="ofc-debugLink" href="#console">
                调试控制台
              </a>
            </div>
          </div>
          <nav class="ofc-nav" aria-label="办公功能">
            {(
              [
                ["scan", "扫描"],
                ["print", "打印"],
                ["jobs", "任务记录"],
              ] as const
            ).map(([id, label]) => (
              <button
                type="button"
                class={`ofc-navBtn ${view() === id ? "ofc-navBtn--on" : ""}`}
                aria-current={view() === id ? "page" : undefined}
                onClick={() => go(id)}
              >
                {navIcon(id)}
                {label}
              </button>
            ))}
          </nav>
        </div>
      </div>

      <div class="ofc-shell">
        <section class="ofc-device" aria-label="当前设备">
          <div class="ofc-deviceMain">
            <DeviceArt />
            <div class="ofc-deviceCopy">
              <div class="ofc-deviceTitleRow">
                <h1 class="ofc-deviceName">
                  <Show
                    when={
                      props.c.availableDevices().length > 1 ||
                      (!props.c.device() && props.c.availableDevices().length > 0)
                    }
                    fallback={props.c.device()?.name ?? "未发现设备"}
                  >
                    <select
                      aria-label={mode() === "scan" ? "选择扫描设备" : "选择打印设备"}
                      disabled={devicesBusy()}
                      onChange={(e) => props.c.selectDevice(e.currentTarget.value)}
                    >
                      <Show when={!props.c.device()}>
                        <option value="" disabled selected>
                          请选择{mode() === "scan" ? "扫描" : "打印"}设备
                        </option>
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
              <p class={hintClass()}>{deviceHint()}</p>
            </div>
          </div>
          <button
            type="button"
            class="ofc-refresh"
            disabled={devicesBusy()}
            aria-label={devicesBusy() ? "正在刷新设备" : "刷新设备"}
            onClick={refreshDevicesOnly}
          >
            <RefreshGlyph />
            <span class="ofc-refreshText">{devicesBusy() ? "刷新中…" : "刷新设备"}</span>
          </button>
        </section>

        {props.c.error() && (
          <div class="otp-alert" role="alert" aria-live="assertive">
            <span>{props.c.error()}</span>
            <button type="button" class="otp-alertDismiss" onClick={() => props.c.clearError()}>
              关闭
            </button>
          </div>
        )}

        <Show when={progressText()}>
          {(text) => (
            <div class="ofc-progress" role="status" aria-live="polite">
              <span>{text()}</span>
            </div>
          )}
        </Show>

        <div class="ofc-workspace" hidden={jobsOpen()}>
          <ControlPanel
            c={props.c}
            office
            mode={mode()}
            onMode={(m) => go(m)}
            pdf={pdf()}
            onPdf={setPdf}
            printForm={printForm()}
            onPrintChange={(patch) => setPrintForm((prev) => ({ ...prev, ...patch }))}
          />
          <div class="ofc-preview" ref={previewAnchor}>
            <PagePreview
              office
              c={props.c}
              mode={mode()}
              pdf={pdf()}
              media={printMedia(printForm(), props.c.capabilities())}
              offsetMm={printOffsetFromForm(printForm())}
            />
          </div>
        </div>

        <div class={`ofc-jobs ${jobsOpen() ? "ofc-jobs--main" : ""}`} hidden={!jobsOpen()}>
          <JobHistory
            c={props.c}
            onPreview={(id) => {
              go("scan");
              props.c.selectScanJob(id);
              previewAnchor?.scrollIntoView({ behavior: "smooth", block: "nearest" });
            }}
          />
        </div>
      </div>
    </div>
  );
};
