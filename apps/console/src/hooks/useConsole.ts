import { createSignal, onCleanup, onMount } from "solid-js";
import {
  OtpError,
  createClient,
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
import { capabilitiesSignature } from "../lib/labels";
import { mergeScanPages } from "../lib/pagesMerge";
import { ScanPageDownloadGate } from "../lib/scanPageDownloads";
import { scanNeedsPageSync } from "../lib/scanPageSync";
import {
  readPendingPrintKey,
  readSelectedScanJobId,
  writePendingPrintKey,
  writeSelectedScanJobId,
} from "../lib/printPendingStorage";
import {
  type PrintRecovery,
  afterLookupNotFound,
  afterPrintHttpError,
  applyLinkedPrintJob,
  applyTrackedJobRevision,
  clearPendingOnTerminalTrack,
  idlePrintRecovery,
  needsPendingPersistence,
  restoreFromStoredKey,
  startPrintAttempt,
} from "../lib/printRecovery";
import { shouldClearPendingOnPrintError } from "../lib/printSubmitErrors";

const POLL_MS = 2500;
const PRINT_SUBMIT_GUARD = "print-submit";
const PRINT_LOOKUP_GUARD = "print-lookup";
const PRINT_RELEASE_GUARD = "print-release";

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
    paperTrays: caps.paperTrays?.length ? caps.paperTrays : ["byPassTray"],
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

function releasePrintGuard(
  current: string | null,
  token: string,
): string | null {
  return current === token ? null : current;
}

function jobRevisionInList(jobs: Job[], jobId: string): Job | undefined {
  return jobs.find((j) => j.jobId === jobId);
}

export function useConsole() {
  const client = createClient();
  const previews = new PreviewStore();

  const [serviceOk, setServiceOk] = createSignal<boolean | null>(null);
  const [serviceMode, setServiceMode] = createSignal<string>("");
  const [wsState, setWsState] = createSignal<WsState>("connecting");
  const [device, setDevice] = createSignal<Device | null>(null);
  const [capabilities, setCapabilities] = createSignal<Capabilities | null>(null);
  const [scanJobs, setScanJobs] = createSignal<Job[]>([]);
  const [printJobs, setPrintJobs] = createSignal<Job[]>([]);
  const [selectedScanJobId, setSelectedScanJobId] = createSignal<string | null>(null);
  const [pages, setPages] = createSignal<Page[]>([]);
  const [previewUrls, setPreviewUrls] = createSignal<Record<string, string>>({});
  const [busy, setBusy] = createSignal<string | null>(null);
  const [printGuard, setPrintGuard] = createSignal<string | null>(null);
  const [printRecovery, setPrintRecovery] = createSignal<PrintRecovery>(
    idlePrintRecovery(),
  );
  const [error, setError] = createSignal<string | null>(null);
  const [lastRefreshAt, setLastRefreshAt] = createSignal<Date | null>(null);

  let deviceOpGen = 0;
  let jobsOpGen = 0;
  let pagesOpGen = 0;
  let pollTimer: ReturnType<typeof setInterval> | undefined;
  let unwatch: (() => void) | undefined;
  let hookAlive = true;
  const pagesSyncInflight = new Map<string, Promise<void>>();
  const pageDownloads = new ScanPageDownloadGate(
    (jobId, pageId) => client.page(jobId, pageId),
    (pageId) => previews.get(pageId) !== undefined,
    (pageId, blob) => {
      const url = previews.set(pageId, blob);
      setPreviewUrls((prev) =>
        prev[pageId] ? prev : { ...prev, [pageId]: url },
      );
    },
  );

  function clearError() {
    setError(null);
  }

  function setUserError(err: unknown) {
    setError(formatUserError(err));
  }

  function syncPendingStorage(r: PrintRecovery) {
    if (needsPendingPersistence(r)) {
      writePendingPrintKey(r.key);
    } else {
      writePendingPrintKey(null);
    }
  }

  function clearPendingPrintState() {
    setPrintRecovery(idlePrintRecovery());
    writePendingPrintKey(null);
  }

  function absorbPrintJobs(incoming: Job[]) {
    if (incoming.length === 0) return;
    const merged = mergeJobList(printJobs(), incoming);
    setPrintJobs(merged);
    setPrintRecovery((prev) => {
      let next = prev;
      if (prev.jobId) {
        const best = jobRevisionInList(merged, prev.jobId);
        if (best) {
          const terminal = clearPendingOnTerminalTrack(prev, best);
          next = terminal ?? applyTrackedJobRevision(prev, best);
        }
      }
      if (next !== prev) {
        if (next.mode === "idle" && !next.key) {
          writePendingPrintKey(null);
        } else {
          syncPendingStorage(next);
        }
      }
      return next;
    });
  }

  function onPrintJobLinked(prev: PrintRecovery, job: Job): PrintRecovery {
    const merged = mergeJobList(printJobs(), [job]);
    const latest = jobRevisionInList(merged, job.jobId) ?? job;
    const { recovery, clearPendingKey } = applyLinkedPrintJob(prev, latest);
    if (clearPendingKey) {
      writePendingPrintKey(null);
    } else {
      syncPendingStorage(recovery);
    }
    setPrintJobs(merged);
    return recovery;
  }

  function resetScanPreviewState() {
    pagesOpGen += 1;
    previews.clear();
    setPreviewUrls({});
    setPages([]);
    pagesSyncInflight.clear();
    pageDownloads.clear();
  }

  function urlsForPages(pageList: Page[]): Record<string, string> {
    const out: Record<string, string> = {};
    for (const p of pageList) {
      const url = previews.get(p.pageId);
      if (url) out[p.pageId] = url;
    }
    return out;
  }

  async function runSyncPagesForJob(jobId: string) {
    const gen = pagesOpGen;
    const hadAny = pages().length > 0;
    if (!hadAny) setBusy((b) => b ?? "pages");
    try {
      const list = await client.pages(jobId);
      if (gen !== pagesOpGen || selectedScanJobId() !== jobId) return;
      let mergedList: Page[] = [];
      setPages((prev) => {
        mergedList = mergeScanPages(prev, list);
        return mergedList;
      });
      const missing = mergedList.filter((p) => !previews.get(p.pageId));
      if (missing.length > 0) {
        setBusy((b) => b ?? "pages");
        await pageDownloads.ensureMany(jobId, missing, () =>
          hookAlive &&
          gen === pagesOpGen &&
          selectedScanJobId() === jobId,
        );
      }
      if (gen !== pagesOpGen || selectedScanJobId() !== jobId) return;
      setPreviewUrls((prev) => {
        const current = mergeScanPages([], pages());
        return { ...prev, ...urlsForPages(current) };
      });
    } catch (e) {
      if (gen === pagesOpGen) setUserError(e);
    } finally {
      if (gen === pagesOpGen) {
        setBusy((b) => releaseBusy(b, "pages"));
      }
    }
  }

  function syncPagesForJob(jobId: string): Promise<void> {
    const inflight = pagesSyncInflight.get(jobId);
    if (inflight) return inflight;
    const work = runSyncPagesForJob(jobId).finally(() => {
      if (pagesSyncInflight.get(jobId) === work) {
        pagesSyncInflight.delete(jobId);
      }
    });
    pagesSyncInflight.set(jobId, work);
    return work;
  }

  async function loadCapabilitiesForDevice(dev: Device, gen: number) {
    const caps = normalizeCapabilities(await client.capabilities(dev.deviceId));
    if (gen !== deviceOpGen) return;
    setCapabilities((prev) => {
      if (prev && capabilitiesSignature(prev) === capabilitiesSignature(caps)) {
        return prev;
      }
      return caps;
    });
  }

  async function applySelectedDevice(dev: Device | null, gen: number) {
    setDevice(dev);
    setCapabilities(null);
    if (!dev) return;
    await loadCapabilitiesForDevice(dev, gen);
  }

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

  async function refreshDevices(options?: { clearPreviousError?: boolean }) {
    const gen = ++deviceOpGen;
    setBusy((b) => b ?? "devices");
    if (options?.clearPreviousError) {
      clearError();
    }
    try {
      const list = await client.discover();
      if (gen !== deviceOpGen) return;
      const currentId = device()?.deviceId;
      const dev =
        (currentId ? list.find((d) => d.deviceId === currentId) : null) ??
        list[0] ??
        null;
      await applySelectedDevice(dev, gen);
      setLastRefreshAt(new Date());
    } catch (e) {
      if (gen === deviceOpGen) setUserError(e);
    } finally {
      if (gen === deviceOpGen) {
        setBusy((b) => releaseBusy(b, "devices"));
      }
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
      setScanJobs((prev) => mergeJobList(prev, scan));
      absorbPrintJobs(print);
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
        absorbPrintJobs([job]);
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
    if (!hookAlive) return;
    stopPolling();
    pollTimer = setInterval(async () => {
      if (!hookAlive) return;
      const active = hasActiveJobs();
      const id = selectedScanJobId();
      let scanJob: Job | undefined;
      if (id) {
        scanJob = scanJobs().find((j) => j.jobId === id);
      }
      const listed = pages();
      const needsPoll =
        active ||
        (!!scanJob &&
          scanNeedsPageSync(scanJob, listed, (pid) =>
            previews.get(pid) !== undefined,
          ));
      if (!needsPoll) return;
      await refreshJobLists();
      if (!id) return;
      scanJob = scanJobs().find((j) => j.jobId === id);
      const listedAfter = pages();
      if (
        scanJob &&
        scanNeedsPageSync(scanJob, listedAfter, (pid) =>
          previews.get(pid) !== undefined,
        )
      ) {
        await syncPagesForJob(id);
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

  async function lookupPendingPrintByKey(key: string) {
    if (printGuard()) return;
    setPrintGuard(PRINT_LOOKUP_GUARD);
    try {
      const job = await client.lookupPrint(key);
      setPrintRecovery((prev) => onPrintJobLinked(prev, job));
      clearError();
    } catch (e) {
      if (e instanceof OtpError && e.code === "job.notFound") {
        setPrintRecovery((prev) => {
          const next = afterLookupNotFound(prev);
          syncPendingStorage(next);
          return next;
        });
      } else {
        setUserError(e);
      }
    } finally {
      setPrintGuard((g) => releasePrintGuard(g, PRINT_LOOKUP_GUARD));
    }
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
    setWsState(state);
    if (state === "connected") {
      void (async () => {
        await initialSnapshot();
        const id = selectedScanJobId();
        if (id) await syncPagesForJob(id);
        const key = printRecovery().key;
        if (key) await lookupPendingPrintByKey(key);
      })();
    }
  }

  onMount(() => {
    const storedKey = readPendingPrintKey();
    if (storedKey) {
      setPrintRecovery(restoreFromStoredKey(storedKey));
    }
    const storedScan = readSelectedScanJobId();
    if (storedScan) {
      setSelectedScanJobId(storedScan);
    }
    void initialSnapshot().then(async () => {
      const id = selectedScanJobId();
      if (id) await syncPagesForJob(id);
      const key = printRecovery().key;
      if (key) await lookupPendingPrintByKey(key);
      startPolling();
    });
    unwatch = client.watch(
      (e) => void onWsEvent(e),
      (s) => onWsConnection(s),
    );
  });

  onCleanup(() => {
    hookAlive = false;
    unwatch?.();
    stopPolling();
    pagesOpGen += 1;
    pagesSyncInflight.clear();
    pageDownloads.clear();
    previews.clear();
  });

  async function submitScan(options: ScanOptions) {
    const dev = device();
    if (!dev || busy() === "scan") return;
    setBusy("scan");
    clearError();
    const key = randomKey("scan");
    try {
      const job = await client.scan(
        { ...options, deviceId: dev.deviceId },
        key,
      );
      setScanJobs((list) => mergeJobList(list, [job]));
      resetScanPreviewState();
      setSelectedScanJobId(job.jobId);
      writeSelectedScanJobId(job.jobId);
      void syncPagesForJob(job.jobId);
      startPolling();
    } catch (e) {
      setUserError(e);
    } finally {
      setBusy((b) => releaseBusy(b, "scan"));
    }
  }

  async function runPrintUpload(
    pdf: Blob,
    options: PrintOptions,
    key: string,
    fromRetry: boolean,
  ) {
    if (printGuard()) return;
    setPrintGuard(PRINT_SUBMIT_GUARD);
    setBusy("print");
    clearError();
    try {
      const job = await client.print(pdf, options, key);
      setPrintRecovery((prev) => onPrintJobLinked(prev, job));
      clearError();
      startPolling();
    } catch (e) {
      if (shouldClearPendingOnPrintError(e) && !fromRetry) {
        clearPendingPrintState();
        setUserError(e);
      } else {
        setPrintRecovery((r) => {
          const next = afterPrintHttpError(r);
          syncPendingStorage(next);
          return next;
        });
        clearError();
      }
    } finally {
      setBusy((b) => releaseBusy(b, "print"));
      setPrintGuard((g) => releasePrintGuard(g, PRINT_SUBMIT_GUARD));
    }
  }

  async function submitPrint(
    pdf: Blob,
    options: PrintOptions,
    pdfName = "document.pdf",
  ) {
    const dev = device();
    if (!dev || busy() === "print") return;

    const prev = printRecovery();
    if (prev.mode === "pending") {
      return;
    }

    const key = randomKey("print");
    const frozenOptions: PrintOptions = {
      ...options,
      deviceId: dev.deviceId,
    };
    writePendingPrintKey(key);
    setPrintRecovery(
      startPrintAttempt(prev, {
        key,
        pdf,
        pdfName,
        options: frozenOptions,
      }),
    );
    await runPrintUpload(pdf, frozenOptions, key, false);
  }

  async function lookupPendingPrint() {
    const key = printRecovery().key;
    if (!key) return;
    await lookupPendingPrintByKey(key);
  }

  async function retrySameKeyPrint() {
    const r = printRecovery();
    if (
      !r.key ||
      !r.pdf ||
      !r.options ||
      r.unknownJob ||
      busy() === "print"
    ) {
      return;
    }
    await runPrintUpload(r.pdf, r.options, r.key, true);
  }

  function releasePrintReconciliation() {
    if (printGuard()) return;
    setPrintGuard(PRINT_RELEASE_GUARD);
    try {
      clearPendingPrintState();
      clearError();
    } finally {
      setPrintGuard((g) => releasePrintGuard(g, PRINT_RELEASE_GUARD));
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
        absorbPrintJobs([job]);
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
      absorbPrintJobs([job]);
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
    writeSelectedScanJobId(jobId);
    if (jobId) void syncPagesForJob(jobId);
  }

  return {
    serviceOk,
    serviceMode,
    wsState,
    device,
    capabilities,
    scanJobs,
    printJobs,
    selectedScanJobId,
    pages,
    previewUrls,
    busy,
    printGuard,
    printRecovery,
    error,
    lastRefreshAt,
    clearError,
    refreshService,
    refreshDevices,
    refreshJobLists,
    submitScan,
    submitPrint,
    lookupPendingPrint,
    retrySameKeyPrint,
    releasePrintReconciliation,
    cancelJob,
    resumePrint,
    selectScanJob,
  };
}

export type ConsoleStore = ReturnType<typeof useConsole>;
