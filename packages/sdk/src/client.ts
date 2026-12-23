import { createHttp } from "./http.js";
import { IdempotencyStore } from "./idempotency.js";
import type {
  ClientOptions,
  Job,
  OriginGrant,
  PairingCode,
  Session,
  JobEvent,
  Kind,
  PrintOptions,
  ScanOptions,
  WatchHandle,
  WatchState,
} from "./types.js";
import { createWatcher } from "./ws.js";

function resolveFetch(options: ClientOptions): typeof fetch {
  if (options.fetch) {
    return options.fetch;
  }
  if (typeof globalThis.fetch !== "function") {
    throw new Error("fetch is not available; pass options.fetch");
  }
  return globalThis.fetch.bind(globalThis);
}

function resolveWebSocket(options: ClientOptions): typeof WebSocket {
  if (options.WebSocket) {
    return options.WebSocket;
  }
  if (typeof globalThis.WebSocket !== "function") {
    throw new Error("WebSocket is not available; pass options.WebSocket");
  }
  return globalThis.WebSocket;
}

export interface OtpClient {
  /** Keeps the Bearer private to this client. Start a new watch after pairing. */
  pair(code: string): Promise<Session>;
  origins(): Promise<OriginGrant[]>;
  authorize(grant: OriginGrant, confirm: true): Promise<PairingCode>;
  revoke(origin: string, confirm: true): Promise<{ ok: true }>;
  health(): ReturnType<ReturnType<typeof createHttp>["health"]>;
  devices(): ReturnType<ReturnType<typeof createHttp>["devices"]>;
  discover(): ReturnType<ReturnType<typeof createHttp>["discover"]>;
  capabilities(deviceId: string): ReturnType<ReturnType<typeof createHttp>["capabilities"]>;
  jobs(kind: Kind): ReturnType<ReturnType<typeof createHttp>["jobs"]>;
  job(kind: Kind, jobId: string): ReturnType<ReturnType<typeof createHttp>["job"]>;
  pages(jobId: string): ReturnType<ReturnType<typeof createHttp>["pages"]>;
  page(jobId: string, pageId: string): Promise<Blob>;
  /** Generate a synthetic A4 marking layer for the Mock worksheet (1–50 pages). */
  mockMarksPdf(pages: number): Promise<Blob>;
  scan(options: ScanOptions, key?: string): Promise<Job>;
  print(pdf: Blob, options: PrintOptions, key?: string): Promise<Job>;
  cancel(kind: Kind, jobId: string): Promise<Job>;
  resumePrint(jobId: string): Promise<Job>;
  watch(
    onEvent: (event: JobEvent) => void,
    onState: (state: WatchState) => void,
  ): WatchHandle;
}

export function createClient(options: ClientOptions = {}): OtpClient {
  const target = options.baseUrl ? new URL(options.baseUrl) : undefined;
  if (target && (!['http:', 'https:'].includes(target.protocol) || target.href !== `${target.origin}/` ||
      !['127.0.0.1', '[::1]', 'localhost'].includes(target.hostname))) {
    throw new Error("Expected an HTTP(S) loopback Agent origin");
  }
  const baseUrl = target?.origin ?? "";
  const sameOrigin = !target || typeof location === "undefined" || location.origin === baseUrl;
  const consoleHeader = options.console ?? sameOrigin;
  if (consoleHeader && !sameOrigin) throw new Error("Console requires same-origin access");
  const fetchImpl = resolveFetch(options);
  const WebSocketImpl = resolveWebSocket(options);
  const http = createHttp({ baseUrl, console: consoleHeader, fetchImpl });
  const idempotency = new IdempotencyStore();

  const submitScan = async (
    scanOptions: ScanOptions,
    key?: string,
  ): Promise<Job> => {
    const idempotencyKey = idempotency.resolve("scan", key);
    return http.scanJob(scanOptions, idempotencyKey);
  };

  const submitPrint = async (
    pdf: Blob,
    printOptions: PrintOptions,
    key?: string,
  ): Promise<Job> => {
    const idempotencyKey = idempotency.resolve("print", key);
    return http.printJob(pdf, printOptions, idempotencyKey);
  };

  return {
    pair: http.pair,
    origins: http.origins,
    authorize: http.authorize,
    revoke: http.revoke,
    health: () => http.health(),
    devices: () => http.devices(),
    discover: () => http.discover(),
    capabilities: (deviceId) => http.capabilities(deviceId),
    jobs: (kind) => http.jobs(kind),
    job: (kind, jobId) => http.job(kind, jobId),
    pages: (jobId) => http.pages(jobId),
    page: (jobId, pageId) => http.pageBlob(jobId, pageId),
    mockMarksPdf: (pages) => http.mockMarksPdf(pages),
    scan: submitScan,
    print: submitPrint,
    cancel: (kind, jobId) => http.cancel(kind, jobId),
    resumePrint: (jobId) => http.resumePrint(jobId),
    watch: (onEvent, onState) =>
      createWatcher(
        { baseUrl, WebSocketImpl },
        { onEvent, onState, http },
      ),
  };
}
