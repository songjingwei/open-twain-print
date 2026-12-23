import { createEffect, createMemo, createSignal, onCleanup, onMount } from "solid-js";
import {
  createClient,
  OtpError,
  type Capabilities as ApiCapabilities,
  type Device,
  type Job,
  type JobEvent,
  type Page,
  type ScanOptions,
  type PrintOptions,
} from "@open-twain-print/sdk";
import { PreviewStore } from "../lib/preview";
import {
  isActiveStatus,
  mergeJobList,
  shouldRefreshJob,
  type WsState,
} from "../lib/jobs";
import { formatUserError } from "../lib/errors";

const POLL_MS = 2500;
const SELECTED_SCAN = "otp.selectedScan";

/** UI-normalized device capabilities (defaults for optional API fields). */
export interface Capabilities {
  dpi: number[];
  colorModes: string[];
  paperSources: string[];
  pageSizes: string[];
  formats: string[];
  paperTrays: string[];
  maxPages: number;
  mockScanScenarios?: string[];
  mockPrintScenarios?: string[];
}

function normalizeCapabilities(caps: ApiCapabilities): Capabilities {
  return {
    dpi: caps.dpi,
    colorModes: caps.colorModes,
    paperSources: caps.paperSources,
    pageSizes: caps.pageSizes,
    formats: caps.formats,
    paperTrays: caps.paperTrays ?? ["byPassTray"],
    maxPages: caps.maxPages ?? 50,
    mockScanScenarios: caps.mockScanScenarios,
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
  const [wsState, setWsState] = createSignal<WsState>("connecting");
  const [devices, setDevices] = createSignal<Device[]>([]);
  const [refreshingDevices, setRefreshingDevices] = createSignal(false);
  const [mode, setMode] = createSignal<"scan" | "print">("scan");
  const [selectedIds, setSelectedIds] = createSignal({ scan: "", print: "" });
  const availableDevices = createMemo(() => devices().filter((dev) => {
    if (dev.discoveryOnly) return mode() === "print" || dev.canScan === true;
    return mode() === "scan" ? dev.canScan !== false : dev.canPrint !== false;
  }));
  const device = createMemo(() => {
    const list = availableDevices();
    return list.find((dev) => dev.deviceId === selectedIds()[mode()])
      ?? list.find((dev) => !dev.discoveryOnly)
      ?? list[0]
      ?? null;
  });
  const jobDeviceId = createMemo(() => {
    const dev = device();
    return dev && !dev.discoveryOnly ? dev.deviceId : null;
  });

  function selectDevice(id: string) {
    if (!availableDevices().some((dev) => dev.deviceId === id)) return;
    clearError();
    setSelectedIds((prev) => ({ ...prev, [mode()]: id }));
  }
  const [capabilities, setCapabilities] = createSignal<Capabilities | null>(null);
  const [scanJobs, setScanJobs] = createSignal<Job[]>([]);
  const [printJobs, setPrintJobs] = createSignal<Job[]>([]);
  const [selectedScanJobId, setSelectedScanJobId] = createSignal<string | null>(null);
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
    setCapabilities(null);
    if (!dev || dev.discoveryOnly) return;
    let stale = false;
    onCleanup(() => { stale = true; });
    void client.capabilities(dev.deviceId).then((caps) => {
      if (!stale) setCapabilities(normalizeCapabilities(caps));
    }).catch((err) => {
      if (!stale) setUserError(err);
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
      setScanJobs((list) => mergeJobList(list, scan));
      setPrintJobs((list) => mergeJobList(list, print));
      if (!selectedScanJobId() && !disposed) {
        const saved = sessionStorage.getItem(SELECTED_SCAN);
        if (saved && scan.some((job) => job.jobId === saved)) selectScanJob(saved);
      }
    } catch (e) {
      if (gen === jobsOpGen) setUserError(e);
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
    if (state === "unauthorized") pollingBlocked = true;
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
    previews.clear();
  });

  async function submitScan(options: ScanOptions) {
    const deviceId = jobDeviceId();
    if (!deviceId || mode() !== "scan" || !capabilities() || busy() === "scan") return;
    setBusy("scan");
    clearError();
    const key = randomKey("scan");
    try {
      const job = await client.scan(
        { ...options, deviceId },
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

  async function submitPrint(pdf: Blob, options: PrintOptions) {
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

  async function resumePrint(jobId: string) {
    const token = `resume-${jobId}`;
    if (busy() === token) return;
    setBusy(token);
    clearError();
    try {
      const job = await client.resumePrint(jobId);
      setPrintJobs((list) => mergeJobList(list, [job]));
      startPolling();
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, token));
    }
  }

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
    wsState,
    devices,
    refreshingDevices,
    mode,
    setMode,
    availableDevices,
    selectDevice,
    device,
    capabilities,
    origins: client.origins,
    authorize: client.authorize,
    revoke: client.revoke,
    mockMarksPdf: client.mockMarksPdf,
    scanJobs,
    printJobs,
    selectedScanJobId,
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
    resumePrint,
    selectScanJob,
  };
}

export type ConsoleStore = ReturnType<typeof useConsole>;
