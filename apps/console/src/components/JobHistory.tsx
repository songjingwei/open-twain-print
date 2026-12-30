import {
  type Component,
  For,
  Show,
  createMemo,
  createSignal,
} from "solid-js";
import type { Job, Kind } from "@open-twain-print/sdk";
import type { ConsoleStore } from "../hooks/useConsole";
import { formatJobStatus, isActiveStatus, isTerminalStatus } from "../lib/jobs";
import { jobProgressLine } from "../lib/deviceStatus";
import { jobStatusDetail } from "../lib/mockScenarios";
import {
  isPrintTrackingFault,
  printJobStatusLabel,
  printTrackingDetails,
  printTrackingSummary,
} from "../lib/printTracking";
import "./history.css";

const PAGE_SIZE = 5;

type Filter = "all" | "scan" | "print";

type HistoryRow = {
  kind: Kind;
  job: Job;
};

function statusDotClass(status: Job["status"]): string {
  switch (status) {
    case "completed":
      return "jh-status-dot--ok";
    case "running":
    case "accepted":
      return "jh-status-dot--active";
    case "paused":
      return "jh-status-dot--warn";
    case "unknown":
      return "jh-status-dot--warn";
    case "cancelled":
      return "jh-status-dot--muted";
    case "failed":
      return "jh-status-dot--danger";
    default:
      return "jh-status-dot--warn";
  }
}

function formatTime(iso: string): string {
  return new Date(iso).toLocaleString("zh-CN", {
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
  });
}

const IconScan: Component = () => (
  <svg
    class="jh-type-svg"
    width="16"
    height="16"
    viewBox="0 0 24 24"
    fill="none"
    aria-hidden="true"
  >
    <path
      d="M4 7h16M6 7V5h12v2M8 11h8M7 15h10M9 19h6"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
    />
  </svg>
);

const IconPrint: Component = () => (
  <svg
    class="jh-type-svg"
    width="16"
    height="16"
    viewBox="0 0 24 24"
    fill="none"
    aria-hidden="true"
  >
    <path
      d="M7 9V5h10v4M6 14h12a2 2 0 0 0 2-2v-1H4v1a2 2 0 0 0 2 2Zm2 5h8"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
    />
  </svg>
);

const IconEmpty: Component = () => (
  <svg
    class="jh-empty-svg"
    width="40"
    height="40"
    viewBox="0 0 24 24"
    fill="none"
    aria-hidden="true"
  >
    <path
      d="M6 6h12v14H6zM9 4h6v2H9zM8 10h8M8 13h5"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
    />
  </svg>
);

const HistoryRowItem: Component<{
  row: HistoryRow;
  c: ConsoleStore;
  onPreview: (id: string) => void;
}> = (props) => {
  const kind = () => props.row.kind;
  const job = () => props.row.job;

  const selected = () =>
    (kind() === "scan" && props.c.selectedScanJobId() === job().jobId) ||
    (kind() === "print" && props.c.selectedPrintJobId?.() === job().jobId);

  const cancelBusy = () => props.c.busy() === `cancel-${job().jobId}`;
  const deleteBusy = () => props.c.busy() === `delete-${job().jobId}`;
  const resumeBusy = () => props.c.busy() === `resume-${job().jobId}`;

  const active = () => isActiveStatus(job().status);
  const terminal = () => isTerminalStatus(job().status);
  const pausedPrint = () =>
    kind() === "print" && job().status === "paused";
  const statusNote = () =>
    jobStatusDetail({
      kind: kind(),
      status: job().status,
      errorCode: job().errorCode,
    });

  const canPreview = () => kind() === "scan" && (job().pageCount > 0 || job().status === "failed");
  const progressLabel = () => jobProgressLine(job());
  const trackingOpen = () =>
    kind() === "print" && selected() && !props.c.printTrackingCollapsed?.();
  const tracking = () => (trackingOpen() ? props.c.printTracking?.() ?? null : null);
  const extraNote = () => {
    if (tracking()) return "";
    const progress = progressLabel();
    const note = statusNote();
    if (progress && note) return `${progress} · ${note}`;
    return progress || note;
  };
  const statusText = () =>
    kind() === "print"
      ? printJobStatusLabel(job().status, tracking())
      : formatJobStatus(job().status);

  const detailLabel = () => {
    if (kind() === "print") return "PDF";
    const n = job().pageCount;
    if (n > 0) return `${n} 页`;
    if (active()) return "生成中";
    return "";
  };

  return (
    <li
      class="jh-row"
      classList={{ "jh-row--selected": selected() }}
    >
      <div
        class="jh-col-type"
        classList={{
          "jh-col-type--scan": kind() === "scan",
          "jh-col-type--print": kind() === "print",
        }}
      >
        <span class="jh-type-icon">
          {kind() === "scan" ? <IconScan /> : <IconPrint />}
        </span>
        <span class="jh-type-label">
          {kind() === "scan" ? "扫描" : "打印"}
        </span>
      </div>
      <div class="jh-col-time" title={job().deviceId}>
        {formatTime(job().createdAt)}
        <div>{props.c.devices().find((d) => d.deviceId === job().deviceId)?.name ?? job().deviceId}</div>
      </div>
      <div class="jh-col-meta">
        <div class="jh-col-detail">{detailLabel()}</div>
        <div class="jh-col-status">
          <span
            class={`jh-status-dot ${statusDotClass(job().status)}`}
            aria-hidden="true"
          />
          <span class="jh-status-text">
            <span>{statusText()}</span>
            <Show when={extraNote()}>
              {(note) => <span class="jh-status-note">· {note()}</span>}
            </Show>
          </span>
        </div>
      </div>
      <div class="jh-col-actions">
        <Show when={canPreview()}>
          <button
            type="button"
            class="jh-link"
            onClick={() => props.onPreview(job().jobId)}
          >
            <span class="jh-link-long">{job().pageCount > 0 ? "查看预览" : "查看失败原因"}</span>
            <span class="jh-link-short">{job().pageCount > 0 ? "预览" : "原因"}</span>
          </button>
        </Show>
        <Show when={kind() === "print"}>
          <button
            type="button"
            class="jh-link"
            onClick={() => props.c.selectPrintJob?.(job().jobId)}
          >
            跟踪出纸
          </button>
        </Show>
        <Show when={pausedPrint()}>
          <button
            type="button"
            class="jh-link"
            disabled={resumeBusy()}
            onClick={() => void props.c.resumePrint(job().jobId)}
          >
            {resumeBusy() ? "继续中…" : "补纸继续"}
          </button>
        </Show>
        <Show when={active()}>
          <button
            type="button"
            class="jh-link jh-link--danger"
            disabled={cancelBusy()}
            onClick={() => void props.c.cancelJob(kind(), job().jobId)}
          >
            {cancelBusy() ? "取消中…" : "取消"}
          </button>
        </Show>
        <Show when={terminal()}>
          <button
            type="button"
            class="jh-link jh-link--danger"
            disabled={deleteBusy()}
            onClick={() => void props.c.deleteJob(kind(), job().jobId)}
          >
            {deleteBusy() ? "删除中…" : "删除"}
          </button>
        </Show>
      </div>
      <Show when={tracking()}>
        {(snapshot) => (
          <div
            class="jh-tracking"
            classList={{ "jh-tracking--fault": isPrintTrackingFault(snapshot()) }}
            role="status"
          >
            <div class="jh-tracking-summary">{printTrackingSummary(snapshot())}</div>
            <ul class="jh-tracking-list">
              <For each={printTrackingDetails(snapshot())}>
                {(line) => <li>{line}</li>}
              </For>
            </ul>
            <div class="jh-tracking-actions">
              <button
                type="button"
                class="jh-link"
                onClick={() => void props.c.refreshPrintTracking?.()}
              >
                刷新出纸
              </button>
              <button
                type="button"
                class="jh-link"
                onClick={() => props.c.collapsePrintTracking?.()}
              >
                收起
              </button>
            </div>
          </div>
        )}
      </Show>
    </li>
  );
};

export const JobHistory: Component<{
  c: ConsoleStore;
  onPreview: (id: string) => void;
}> = (props) => {
  const [filter, setFilter] = createSignal<Filter>("all");
  const [expanded, setExpanded] = createSignal(false);

  const rows = createMemo<HistoryRow[]>(() => {
    const scan = props.c
      .scanJobs()
      .map((job) => ({ kind: "scan" as const, job }));
    const print = props.c
      .printJobs()
      .map((job) => ({ kind: "print" as const, job }));
    return [...scan, ...print].sort(
      (a, b) =>
        new Date(b.job.createdAt).getTime() -
        new Date(a.job.createdAt).getTime(),
    );
  });

  const filtered = createMemo(() => {
    const f = filter();
    if (f === "all") return rows();
    return rows().filter((r) => r.kind === f);
  });

  const visible = createMemo(() => {
    const list = filtered();
    if (expanded() || list.length <= PAGE_SIZE) return list;
    return list.slice(0, PAGE_SIZE);
  });

  const hiddenCount = createMemo(() =>
    Math.max(0, filtered().length - PAGE_SIZE),
  );

  return (
    <section class="jh-card" aria-labelledby="jh-title">
      <header class="jh-head">
        <div class="jh-title-wrap">
          <h2 id="jh-title" class="jh-title">
            任务记录
          </h2>
          <span class="jh-count" aria-label={`共 ${filtered().length} 条`}>
            {filtered().length}
          </span>
        </div>
        <div class="jh-filters" role="tablist" aria-label="任务类型筛选">
          {(
            [
              ["all", "全部"],
              ["scan", "扫描"],
              ["print", "打印"],
            ] as const
          ).map(([value, label]) => (
            <button
              type="button"
              role="tab"
              class="jh-filter"
              classList={{ "jh-filter--on": filter() === value }}
              aria-selected={filter() === value}
              onClick={() => {
                setFilter(value);
                setExpanded(false);
              }}
            >
              {label}
            </button>
          ))}
        </div>
      </header>

      <Show
        when={filtered().length > 0}
        fallback={
          <div class="jh-empty">
            <IconEmpty />
            <p class="jh-empty-text">暂无任务记录</p>
            <p class="jh-empty-hint">
              提交扫描或打印后，将在此显示进度与操作。
            </p>
          </div>
        }
      >
        <ul class="jh-list">
          <For each={visible()}>
            {(row) => (
              <HistoryRowItem row={row} c={props.c} onPreview={props.onPreview} />
            )}
          </For>
        </ul>
        <Show when={!expanded() && hiddenCount() > 0}>
          <button
            type="button"
            class="jh-more"
            onClick={() => setExpanded(true)}
          >
            展开其余 {hiddenCount()} 条
          </button>
        </Show>
      </Show>
    </section>
  );
};
