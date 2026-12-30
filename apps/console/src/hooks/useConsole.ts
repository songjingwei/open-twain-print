import { createEffect, createMemo, createSignal, onCleanup, onMount, untrack } from "solid-js";
import {
  createClient,
  OtpError,
  type Device,
  type Job,
  type JobEvent,
  type Page,
  type PrintTracking,
} from "@open-twain-print/sdk";
import { PreviewStore } from "../lib/preview";
import {
  isActiveStatus,
  mergeJobList,
  reconcileJobList,
  shouldRefreshJob,
  type WsState,
} from "../lib/jobs";
import { formatUserError } from "../lib/errors";
import { requiresExplicitScannerSelection, supportsRealScanOptions } from "../lib/deviceOptions";
import {
  fetchMockMarksPdf,
  type ConsolePrintOptions,
  type ConsoleScanOptions,
  type RawCapabilities,
} from "../lib/mockScenarios";
import {
  isNewerPrintTracking,
  PRINT_TRACKING_POLL_MS,
  shouldStopPrintTrackingPoll,
} from "../lib/printTracking";

const POLL_MS = 2500;
export const DEVICE_STATUS_POLL_MS = 4000;
export { PRINT_TRACKING_POLL_MS };
const SELECTED_SCAN = "otp.selectedScan";

/** UI-normalized device capabilities (defaults for optional API fields). */
export interface Capabilities {
  dpi: number[];
  colorModes: string[];
  paperSources: string[];
  pageSizes: string[];
  formats: string[];
  paperTrays: string[];
  scanControls?: RawCapabilities["scanControls"];
  scanPaperSizes?: RawCapabilities["scanPaperSizes"];
  printPaperSizes?: RawCapabilities["printPaperSizes"];
  scanSources?: RawCapabilities["scanSources"];
  maxPages: number;
  mockScanScenarios?: string[];
  printOptions?: RawCapabilities["printOptions"];
  mockPrintScenarios?: string[];
}

function normalizeCapabilities(caps: RawCapabilities): Capabilities {
  const { maxPages } = caps;
  return {
    dpi: Array.isArray(caps.dpi) ? caps.dpi : [],
    colorModes: Array.isArray(caps.colorModes) ? caps.colorModes : [],
    paperSources: Array.isArray(caps.paperSources) ? caps.paperSources : [],
    pageSizes: Array.isArray(caps.pageSizes) ? caps.pageSizes : [],
    formats: Array.isArray(caps.formats) ? caps.formats : [],
    paperTrays: caps.paperTrays ?? ["byPassTray"],
    scanControls: caps.scanControls,
    scanPaperSizes: caps.scanPaperSizes,
    printPaperSizes: caps.printPaperSizes,
    scanSources: caps.scanSources === undefined ? undefined : Array.isArray(caps.scanSources) ? caps.scanSources : [],
    maxPages: maxPages && Number.isSafeInteger(maxPages) && maxPages > 0 ? maxPages : 50,
    mockScanScenarios: caps.mockScanScenarios,
    printOptions: caps.printOptions,
    mockPrintScenarios: caps.mockPrintScenarios,
  };
}

function randomKey(prefix: string): string {
  const bytes = new Uint8Array(8);
  crypto.getRandomValues(bytes);
  return `${prefix}-${[...bytes].map((b) => b.toString(16).padStart(2, "0")).join("")}`;
}

function releaseBusy(current: string | null, key: string): string | null {
  return current === key ? null : current;
}

export function useConsole() {
  const client = createClient();
  const previews = new PreviewStore();

  const [serviceOk, setServiceOk] = createSignal<boolean | null>(null);
  const [serviceMode, setServiceMode] = createSignal<string>("");
  const [appVersion, setAppVersion] = createSignal("");
  const [update, setUpdate] = createSignal<{
    currentVersion: string;
    latestVersion?: string | null;
    updateAvailable: boolean;
    busyBlocked: boolean;
    status: string;
    notes?: string | null;
  } | null>(null);
  const [updateBusy, setUpdateBusy] = createSignal(false);
  const [wsState, setWsState] = createSignal<WsState>("connecting");
  const [devices, setDevices] = createSignal<Device[]>([]);
  const [refreshingDevices, setRefreshingDevices] = createSignal(false);
  const [mode, setMode] = createSignal<"scan" | "print">("scan");
  const [selectedIds, setSelectedIds] = createSignal({ scan: "", print: "" });
  const [confirmedScannerId, setConfirmedScannerId] = createSignal<string | null>(null);
  const availableDevices = createMemo(() => devices().filter((dev) => {
    if (dev.discoveryOnly) return mode() === "print" || dev.canScan === true;
    return mode() === "scan" ? dev.canScan !== false : dev.canPrint !== false;
  }));
  const device = createMemo(() => {
    const list = availableDevices();
    const selected = list.find((dev) => dev.deviceId === selectedIds()[mode()]);
    if (mode() === "print") {
      return selected ?? list.find((dev) => !dev.discoveryOnly && dev.mock !== false)
        ?? list.find((dev) => dev.discoveryOnly) ?? null;
    }
    if (selected && (!requiresExplicitScannerSelection(selected) ||
      selected.deviceId === confirmedScannerId())) return selected;
    return list.find((dev) => !dev.discoveryOnly && !requiresExplicitScannerSelection(dev))
      ?? list.find((dev) => dev.discoveryOnly)
      ?? null;
  });
  const jobDeviceId = createMemo(() => {
    const dev = device();
    return dev && !dev.discoveryOnly ? dev.deviceId : null;
  });

  function selectDevice(id: string) {
    if (refreshingDevices()) return;
    const dev = availableDevices().find((candidate) => candidate.deviceId === id);
    if (!dev) return;
    clearError();
    if (mode() === "scan") {
      setConfirmedScannerId(requiresExplicitScannerSelection(dev) ? id : null);
    }
    setSelectedIds((prev) => ({ ...prev, [mode()]: id }));
  }
  const [loadedCapabilities, setLoadedCapabilities] = createSignal<{ device: Device; value: Capabilities } | null>(null);
  const capabilities = createMemo(() => {
    const loaded = loadedCapabilities();
    return loaded && loaded.device === device() ? loaded.value : null;
  });
  const [deviceStatus, setDeviceStatus] = createSignal<Device | null>(null);
  const statusDeviceId = createMemo(() => device()?.deviceId ?? null);
  const liveDevice = createMemo(() => {
    const listed = device();
    const live = deviceStatus();
    if (!listed) return null;
    if (!live || live.deviceId !== listed.deviceId) return listed;
    return { ...listed, status: live.status || listed.status, telemetry: live.telemetry };
  });
  const [scanJobs, setScanJobs] = createSignal<Job[]>([]);
  const [printJobs, setPrintJobs] = createSignal<Job[]>([]);
  const [selectedScanJobId, setSelectedScanJobId] = createSignal<string | null>(null);
  const [selectedPrintJobId, setSelectedPrintJobId] = createSignal<string | null>(null);
  const [printTracking, setPrintTracking] = createSignal<PrintTracking | null>(null);
  const [printTrackingCollapsed, setPrintTrackingCollapsed] = createSignal(false);
  const [pages, setPages] = createSignal<Page[]>([]);
  const [previewUrls, setPreviewUrls] = createSignal<Record<string, string>>({});
  const [busy, setBusy] = createSignal<string | null>(null);
  const [error, setError] = createSignal<string | null>(null);
  const [lastRefreshAt, setLastRefreshAt] = createSignal<Date | null>(null);

  let jobsOpGen = 0;
  let pagesOpGen = 0;
  let syncing = false;
  let syncAgain = false;
  let disposed = false;
  let pollingBlocked = false;
  let polling = false;
  let pageError: string | null = null;
  const [printing, setPrinting] = createSignal(false);
  let pollTimer: ReturnType<typeof setInterval> | undefined;
  let statusTimer: ReturnType<typeof setTimeout> | undefined;
  let statusGen = 0;
  let trackingTimer: ReturnType<typeof setTimeout> | undefined;
  let trackingGen = 0;
  let trackingInFlight = false;
  let trackingUnsupported = false;
  let trackingSoftFailures = 0;
  let unwatch: (() => void) | undefined;

  function clearError() {
    setError(null);
  }

  function setUserError(err: unknown) {
    if (err instanceof OtpError && err.isUnauthorized()) pollingBlocked = true;
    setError(formatUserError(err));
  }

  function clearPageError() {
    if (pageError && error() === pageError) clearError();
    pageError = null;
  }

  function resetScanPreviewState() {
    pagesOpGen += 1;
    syncing = syncAgain = false;
    setBusy((b) => releaseBusy(b, "pages"));
    clearPageError();
    previews.clear();
    setPreviewUrls({});
    setPages([]);
  }

  function urlsForPages(pageList: Page[]): Record<string, string> {
    const out: Record<string, string> = {};
    for (const p of pageList) {
      const url = previews.get(p.pageId);
      if (url) out[p.pageId] = url;
    }
    return out;
  }

  async function fetchPageBlob(jobId: string, page: Page, gen: number) {
    if (previews.get(page.pageId)) {
      const existing = previews.get(page.pageId)!;
      setPreviewUrls((prev) =>
        prev[page.pageId] ? prev : { ...prev, [page.pageId]: existing },
      );
      return;
    }
    const blob = await client.page(jobId, page.pageId);
    if (gen !== pagesOpGen || selectedScanJobId() !== jobId) return;
    const url = previews.set(page.pageId, blob);
    setPreviewUrls((prev) => ({ ...prev, [page.pageId]: url }));
  }

  async function syncPagesForJob(jobId: string) {
    if (disposed || selectedScanJobId() !== jobId) return;
    if (syncing) {
      syncAgain = true;
      return;
    }
    syncing = true;
    const gen = pagesOpGen;
    if (!pages().length) setBusy((b) => b ?? "pages");
    try {
      const list = await client.pages(jobId);
      if (gen !== pagesOpGen || selectedScanJobId() !== jobId) return;
      const sorted = [...list].sort((a, b) => a.sequence - b.sequence);
      setPages(sorted);

      const missing = sorted.filter((p) => !previews.get(p.pageId));
      if (missing.length > 0) {
        setBusy((b) => b ?? "pages");
        for (const p of missing) {
          if (gen !== pagesOpGen) return;
          await fetchPageBlob(jobId, p, gen);
        }
      }

      if (gen !== pagesOpGen || selectedScanJobId() !== jobId) return;
      setPreviewUrls(urlsForPages(sorted));
      clearPageError();
    } catch (e) {
      if (gen === pagesOpGen) {
        setUserError(e);
        pageError = error();
      }
    } finally {
      if (gen === pagesOpGen) {
        syncing = false;
        setBusy((b) => releaseBusy(b, "pages"));
        if (syncAgain) {
          syncAgain = false;
          void syncPagesForJob(jobId);
        }
      }
    }
  }

  createEffect(() => {
    const dev = device();
    setLoadedCapabilities(null);
    if (!dev || dev.discoveryOnly) return;
    let stale = false;
    onCleanup(() => { stale = true; });
    void client.capabilities(dev.deviceId).then((caps) => {
      if (!stale && caps) setLoadedCapabilities({ device: dev, value: normalizeCapabilities(caps) });
    }).catch((err) => {
      if (!stale) setUserError(err);
    });
  });

  function markStatusStale(id: string) {
    setDeviceStatus((prev) => {
      if (!prev || prev.deviceId !== id || !prev.telemetry?.live) return prev;
      return { ...prev, telemetry: { ...prev.telemetry, live: false } };
    });
  }

  const feederFailure = createMemo(() => {
    if (mode() !== "scan") return null;
    const latest = scanJobs().find(job => job.deviceId === statusDeviceId());
    return latest?.status === "failed" && latest.errorCode === "device.outOfPaper" ? latest.jobId : null;
  });

  createEffect(() => {
    const id = statusDeviceId();
    if (feederFailure() && id) untrack(() => markStatusStale(id));
    const gen = ++statusGen;
    if (statusTimer !== undefined) {
      clearTimeout(statusTimer);
      statusTimer = undefined;
    }
    if (!id) {
      setDeviceStatus(null);
      return;
    }
    const tick = async () => {
      if (disposed || gen !== statusGen) return;
      try {
        const snapshot = await client.deviceStatus(id);
        if (disposed || gen !== statusGen) return;
        setDeviceStatus(snapshot);
      } catch (err) {
        if (disposed || gen !== statusGen) return;
        if (err instanceof OtpError && (err.status === 404 || err.status === 405)) {
          setDeviceStatus(null);
          statusGen += 1;
          return;
        }
        markStatusStale(id);
      }
      if (!disposed && gen === statusGen) {
        statusTimer = setTimeout(() => void tick(), DEVICE_STATUS_POLL_MS);
      }
    };
    void tick();
    onCleanup(() => {
      if (gen === statusGen) statusGen += 1;
      if (statusTimer !== undefined) {
        clearTimeout(statusTimer);
        statusTimer = undefined;
      }
    });
  });

  async function refreshService() {
    try {
      const h = await client.health();
      setServiceOk(h.status === "ok");
      setServiceMode(String(h.mode ?? ""));
    } catch {
      setServiceOk(false);
      setServiceMode("");
    }
    try {
      const v = await client.version();
      setAppVersion(v.version ?? "");
    } catch {
      setAppVersion("");
    }
  }

  async function checkUpdate() {
    if (updateBusy()) return;
    setUpdateBusy(true);
    clearError();
    try {
      const response = await fetch("/api/v1/update/check", {
        method: "POST",
        credentials: "omit",
        cache: "no-store",
        headers: { "X-OTP-Local": "1" },
      });
      if (!response.ok) throw new OtpError(response.status, "update.checkFailed", "检查更新失败");
      setUpdate(await response.json());
    } catch (e) {
      setUserError(e);
    } finally {
      setUpdateBusy(false);
    }
  }

  async function applyUpdate() {
    if (updateBusy()) return;
    if (!window.confirm("将下载发行包并校验 SHA256，再覆盖安装。进行中的扫描/打印会中断。确认现在升级？"))
      return;
    setUpdateBusy(true);
    clearError();
    try {
      const response = await fetch("/api/v1/update/apply", {
        method: "POST",
        credentials: "omit",
        cache: "no-store",
        headers: { "X-OTP-Local": "1" },
      });
      if (!response.ok) throw new OtpError(response.status, "update.applyFailed", "安装更新失败");
      const result = await response.json() as { started?: boolean; status?: string };
      if (result.started) {
        setError("安装程序已启动，窗口可能会关闭。完成后请再打开本页。");
      } else if (result.status === "busy") {
        setError("有扫描或打印任务进行中，请完成或取消后再升级。");
      } else if (result.status === "missing-hash" || result.status === "hash-mismatch") {
        setError("发行包校验失败，未安装。请稍后重试或到 GitHub Releases 手动下载。");
      } else {
        setError("没有可安装的更新。");
      }
    } catch (e) {
      setUserError(e);
    } finally {
      setUpdateBusy(false);
    }
  }

  async function refreshDevices() {
    if (disposed || refreshingDevices()) return;
    setRefreshingDevices(true);
    clearError();
    try {
      const list = await client.discover().catch((e: unknown) => {
        if (e instanceof OtpError && (e.status === 404 || e.status === 405) && !disposed) {
          return client.devices();
        }
        throw e;
      });
      if (disposed) return;

      const confirmedId = confirmedScannerId();
      if (confirmedId && !list.some((dev) => dev.deviceId === confirmedId && dev.canScan !== false && requiresExplicitScannerSelection(dev))) {
        setConfirmedScannerId(null);
        setSelectedIds((prev) => ({ ...prev, scan: "" }));
      }
      setDevices(list);
      setLastRefreshAt(new Date());
    } catch (e) {
      if (!disposed) setUserError(e);
    } finally {
      if (!disposed) setRefreshingDevices(false);
    }
  }

  async function refreshJobLists() {
    const gen = ++jobsOpGen;
    try {
      const [scan, print] = await Promise.all([
        client.jobs("scan"),
        client.jobs("print"),
      ]);
      if (gen !== jobsOpGen) return;
      setScanJobs((list) => reconcileJobList(list, scan));
      setPrintJobs((list) => reconcileJobList(list, print));
      const selected = selectedScanJobId();
      if (selected && !scan.some((job) => job.jobId === selected))
        selectScanJob(null);
      else if (!selected && !disposed) {
        const saved = sessionStorage.getItem(SELECTED_SCAN);
        if (saved && scan.some((job) => job.jobId === saved)) selectScanJob(saved);
      }
      const tracked = selectedPrintJobId();
      if (tracked && !print.some((job) => job.jobId === tracked)) selectPrintJob(null);
    } catch (e) {
      if (gen === jobsOpGen) setUserError(e);
    }
  }

  function dropJob(kind: "scan" | "print", jobId: string) {
    if (kind === "scan") {
      setScanJobs((list) => list.filter((j) => j.jobId !== jobId));
      if (selectedScanJobId() === jobId) selectScanJob(null);
    } else {
      setPrintJobs((list) => list.filter((j) => j.jobId !== jobId));
      if (selectedPrintJobId() === jobId) selectPrintJob(null);
    }
  }

  async function refreshSingleJob(kind: "scan" | "print", jobId: string) {
    try {
      const job = await client.job(kind, jobId);
      if (kind === "scan") {
        setScanJobs((list) => mergeJobList(list, [job]));
      } else {
        setPrintJobs((list) => mergeJobList(list, [job]));
      }
      return job;
    } catch (e) {
      if (e instanceof OtpError && e.status === 404 && e.code === "job.notFound") {
        dropJob(kind, jobId);
        return undefined;
      }
      setUserError(e);
      return undefined;
    }
  }

  function hasActiveJobs(): boolean {
    return [...scanJobs(), ...printJobs()].some((j) => isActiveStatus(j.status));
  }

  function startPolling() {
    if (disposed || pollTimer !== undefined) return;
    pollTimer = setInterval(async () => {
      if (polling || pollingBlocked) return;
      polling = true;
      try {
        if (hasActiveJobs() || wsState() === "degraded") await refreshJobLists();
        const id = selectedScanJobId();
        if (!id || syncing || pollingBlocked) return;
        const job = scanJobs().find((j) => j.jobId === id);
        if (job && (pages().length < job.pageCount || pages().some(p => !previews.get(p.pageId)))) {
          await syncPagesForJob(id);
        }
      } finally {
        polling = false;
      }
    }, POLL_MS);
  }

  function stopPolling() {
    if (pollTimer !== undefined) {
      clearInterval(pollTimer);
      pollTimer = undefined;
    }
  }

  async function initialSnapshot() {
    await refreshService();
    await Promise.all([refreshDevices(), refreshJobLists()]);
  }

  async function onWsEvent(event: JobEvent) {
    if (event.type === "scan.jobDeleted" || event.type === "print.jobDeleted") {
      dropJob(event.type.startsWith("print") ? "print" : "scan", event.jobId);
      return;
    }
    const allJobs = [...scanJobs(), ...printJobs()];
    const hint = shouldRefreshJob(allJobs, event);
    let updatedJob: Job | undefined;
    if (hint) {
      updatedJob = await refreshSingleJob(hint.kind, hint.jobId);
    } else if (event.type.endsWith("jobStatusChanged")) {
      await refreshJobLists();
    }

    if (event.type === "scan.pageCompleted") {
      if (selectedScanJobId() === event.jobId) {
        await syncPagesForJob(event.jobId);
      }
    }

    if (event.type === "scan.jobStatusChanged") {
      const job =
        updatedJob ?? scanJobs().find((j) => j.jobId === event.jobId);
      if (job && selectedScanJobId() === event.jobId) {
        await syncPagesForJob(event.jobId);
      }
    }

    if (event.type.endsWith("jobStatusChanged")) {
      startPolling();
    }
  }

  function onWsConnection(state: WsState) {
    const prev = wsState();
    setWsState(state);
    if (state === "connected" && prev !== "connected") {
      pollingBlocked = false;
      void (async () => {
        await initialSnapshot();
        const id = selectedScanJobId();
        if (id) await syncPagesForJob(id);
      })();
    }
  }

  onMount(() => {
    void initialSnapshot().then(() => startPolling());
    unwatch = client.watch(
      (e) => void onWsEvent(e),
      (s) => onWsConnection(s),
    );
  });

  onCleanup(() => {
    disposed = true;
    pagesOpGen += 1;
    unwatch?.();
    stopPolling();
    statusGen += 1;
    trackingGen += 1;
    if (statusTimer !== undefined) {
      clearTimeout(statusTimer);
      statusTimer = undefined;
    }
    if (trackingTimer !== undefined) {
      clearTimeout(trackingTimer);
      trackingTimer = undefined;
    }
    previews.clear();
  });

  async function submitScan(options: ConsoleScanOptions) {
    const dev = device();
    const caps = capabilities();
    if (disposed || !dev || dev.discoveryOnly || mode() !== "scan" ||
      !caps || refreshingDevices() || busy() === "scan") return;
    let request = options;
    if (requiresExplicitScannerSelection(dev)) {
      if (confirmedScannerId() !== dev.deviceId || !supportsRealScanOptions(caps, options)) return;
      const { mockPages, mockScenario, mockFaultPage, ...realOptions } = options;
      request = realOptions;
    }
    setBusy("scan");
    clearError();
    const key = randomKey("scan");
    try {
      const job = await client.scan(
        { ...request, deviceId: dev.deviceId },
        key,
      );
      setScanJobs((list) => mergeJobList(list, [job]));
      selectScanJob(job.jobId);
      startPolling();
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, "scan"));
    }
  }

  async function submitPrint(pdf: Blob, options: ConsolePrintOptions) {
    const deviceId = jobDeviceId();
    if (!deviceId || mode() !== "print" || !capabilities() || printing()) return;
    setPrinting(true);
    clearError();
    const request = { ...options, deviceId };
    let submitted = false;
    try {
      // Remember only a fingerprint and the key, never the PDF. A lost response
      // can then be reconciled even after reloading this tab.
      const bytes = await new Blob([JSON.stringify(request), pdf]).arrayBuffer();
      const digest = await crypto.subtle.digest("SHA-256", bytes);
      if (disposed || !devices().some((dev) => dev.deviceId === deviceId && !dev.discoveryOnly && dev.canPrint !== false)) return;
      const pending = `otp.print.${Array.from(new Uint8Array(digest)).join("-")}`;
      const key = sessionStorage.getItem(pending) ?? randomKey("print");
      sessionStorage.setItem(pending, key);
      submitted = true;
      const job = await client.print(pdf, request, key);
      sessionStorage.removeItem(pending);
      setPrintJobs((list) => mergeJobList(list, [job]));
      selectPrintJob(job.jobId);
      startPolling();
    } catch (e) {
      if (submitted && (!(e instanceof OtpError) || e.status >= 500)) {
        setError("打印提交结果未确认。请先核对任务记录，如需重试，请在本标签页使用相同设备、PDF 和参数重新提交。");
        void refreshJobLists();
      } else {
        setUserError(e);
      }
    } finally {
      setPrinting(false);
    }
  }

  async function cancelJob(kind: "scan" | "print", jobId: string) {
    const token = `cancel-${jobId}`;
    if (busy() === token) return;
    setBusy(token);
    clearError();
    try {
      const job = await client.cancel(kind, jobId);
      if (kind === "scan") {
        setScanJobs((list) => mergeJobList(list, [job]));
      } else {
        setPrintJobs((list) => mergeJobList(list, [job]));
      }
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, token));
    }
  }

  async function deleteJob(kind: "scan" | "print", jobId: string) {
    const token = `delete-${jobId}`;
    if (busy() === token) return;
    const label = kind === "print" ? "打印" : "扫描";
    if (!window.confirm(`将从本机删除这条${label}记录及其扫描页/打印文件，无法恢复。是否删除？`))
      return;
    setBusy(token);
    clearError();
    try {
      await client.deleteJob(kind, jobId);
      dropJob(kind, jobId);
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, token));
    }
  }

  async function resumePrint(jobId: string) {
    const token = `resume-${jobId}`;
    if (busy() === token) return;
    setBusy(token);
    clearError();
    try {
      const job = await client.resumePrint(jobId);
      setPrintJobs((list) => mergeJobList(list, [job]));
      selectPrintJob(job.jobId);
      startPolling();
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, token));
    }
  }

  function markTrackingStale() {
    setPrintTracking((prev) => {
      if (!prev || !prev.live) return prev;
      return { ...prev, live: false };
    });
  }

  function resetTrackingSession() {
    trackingGen += 1;
    trackingInFlight = false;
    trackingUnsupported = false;
    trackingSoftFailures = 0;
    setPrintTrackingCollapsed(false);
    if (trackingTimer !== undefined) {
      clearTimeout(trackingTimer);
      trackingTimer = undefined;
    }
  }

  function selectPrintJob(jobId: string | null) {
    if (jobId === selectedPrintJobId()) {
      if (jobId && printTrackingCollapsed()) {
        setPrintTrackingCollapsed(false);
        return;
      }
      if (jobId) void refreshPrintTracking();
      return;
    }
    resetTrackingSession();
    setSelectedPrintJobId(jobId);
    setPrintTracking(null);
  }

  function collapsePrintTracking() {
    setPrintTrackingCollapsed(true);
  }

  async function refreshPrintTracking() {
    const id = selectedPrintJobId();
    if (!id || disposed || trackingInFlight || trackingUnsupported) return;
    trackingInFlight = true;
    const gen = trackingGen;
    try {
      const snapshot = await client.printTracking(id);
      if (disposed || gen !== trackingGen || selectedPrintJobId() !== id) return;
      if (snapshot.jobId && snapshot.jobId !== id) return;
      trackingSoftFailures = snapshot.state === "unknown" ? trackingSoftFailures + 1 : 0;
      setPrintTracking((prev) => (isNewerPrintTracking(snapshot, prev) ? snapshot : prev));
    } catch (err) {
      if (disposed || gen !== trackingGen || selectedPrintJobId() !== id) return;
      if (err instanceof OtpError && (err.status === 404 || err.status === 405)) {
        trackingUnsupported = true;
        setPrintTracking({
          jobId: id,
          source: "none",
          externalJobId: null,
          state: "unavailable",
          reasons: [],
          impressionsCompleted: null,
          impressionsTotal: null,
          sheetsCompleted: null,
          sheetsTotal: null,
          observedAt: new Date().toISOString(),
          live: false,
        });
        return;
      }
      trackingSoftFailures += 1;
      markTrackingStale();
    } finally {
      if (gen === trackingGen) trackingInFlight = false;
    }
  }

  createEffect(() => {
    const id = selectedPrintJobId();
    const collapsed = printTrackingCollapsed();
    const gen = ++trackingGen;
    if (trackingTimer !== undefined) {
      clearTimeout(trackingTimer);
      trackingTimer = undefined;
    }
    if (!id) {
      setPrintTracking(null);
      return;
    }
    if (collapsed) return;
    const tick = async () => {
      if (disposed || gen !== trackingGen) return;
      if (!trackingInFlight) await refreshPrintTracking();
      if (disposed || gen !== trackingGen) return;
      const current = printTracking();
      const currentJob = printJobs().find((item) => item.jobId === id);
      if (shouldStopPrintTrackingPoll(current, currentJob, {
        unsupported: trackingUnsupported,
        softFailures: trackingSoftFailures,
        collapsed: printTrackingCollapsed(),
      })) return;
      trackingTimer = setTimeout(() => void tick(), PRINT_TRACKING_POLL_MS);
    };
    void tick();
    onCleanup(() => {
      if (gen === trackingGen) trackingGen += 1;
      if (trackingTimer !== undefined) {
        clearTimeout(trackingTimer);
        trackingTimer = undefined;
      }
    });
  });

  function selectScanJob(jobId: string | null) {
    if (jobId === selectedScanJobId()) return;
    resetScanPreviewState();
    setSelectedScanJobId(jobId);
    if (jobId) void syncPagesForJob(jobId);
    try {
      if (jobId) sessionStorage.setItem(SELECTED_SCAN, jobId);
      else sessionStorage.removeItem(SELECTED_SCAN);
    } catch {
      // Storage restrictions should not prevent viewing an accepted scan.
    }
  }

  return {
    serviceOk,
    serviceMode,
    appVersion,
    update,
    updateBusy,
    checkUpdate,
    applyUpdate,
    wsState,
    devices,
    refreshingDevices,
    mode,
    setMode,
    availableDevices,
    selectDevice,
    device,
    liveDevice,
    deviceStatus,
    capabilities,
    mockMarksPdf: fetchMockMarksPdf,
    scanJobs,
    printJobs,
    selectedScanJobId,
    selectedPrintJobId,
    printTracking,
    printTrackingCollapsed,
    pages,
    previewUrls,
    busy: () => printing() ? "print" : busy(),
    error,
    lastRefreshAt,
    clearError,
    refreshService,
    refreshDevices,
    refreshJobLists,
    submitScan,
    submitPrint,
    cancelJob,
    deleteJob,
    resumePrint,
    selectScanJob,
    selectPrintJob,
    collapsePrintTracking,
    refreshPrintTracking,
  };
}

export type ConsoleStore = ReturnType<typeof useConsole>;
