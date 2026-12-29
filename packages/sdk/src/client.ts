import { createHttp } from "./http.js";
import { IdempotencyStore } from "./idempotency.js";
import type {
  ClientOptions,
  Job,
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
  health(): ReturnType<ReturnType<typeof createHttp>["health"]>;
  version(): ReturnType<ReturnType<typeof createHttp>["version"]>;
  devices(): ReturnType<ReturnType<typeof createHttp>["devices"]>;
  discover(): ReturnType<ReturnType<typeof createHttp>["discover"]>;
  capabilities(deviceId: string): ReturnType<ReturnType<typeof createHttp>["capabilities"]>;
  deviceStatus(deviceId: string): ReturnType<ReturnType<typeof createHttp>["deviceStatus"]>;
  jobs(kind: Kind): ReturnType<ReturnType<typeof createHttp>["jobs"]>;
  job(kind: Kind, jobId: string): ReturnType<ReturnType<typeof createHttp>["job"]>;
  pages(jobId: string): ReturnType<ReturnType<typeof createHttp>["pages"]>;
  page(jobId: string, pageId: string): Promise<Blob>;
  scan(options: ScanOptions, key?: string): Promise<Job>;
  print(pdf: Blob, options: PrintOptions, key?: string): Promise<Job>;
  cancel(kind: Kind, jobId: string): Promise<Job>;
  deleteJob(kind: Kind, jobId: string): Promise<void>;
  resumePrint(jobId: string): Promise<Job>;
  printTracking(jobId: string): ReturnType<ReturnType<typeof createHttp>["printTracking"]>;
  watch(
    onEvent: (event: JobEvent) => void,
    onState: (state: WatchState) => void,
  ): WatchHandle;
}

export function createClient(options: ClientOptions = {}): OtpClient {
  const target = options.baseUrl ? new URL(options.baseUrl) : undefined;
  if (target && (!["http:", "https:"].includes(target.protocol) || target.href !== `${target.origin}/` ||
      !["127.0.0.1", "[::1]", "localhost"].includes(target.hostname))) {
    throw new Error("Expected an HTTP(S) loopback Agent origin");
  }
  const baseUrl = target?.origin ?? "";
  const fetchImpl = resolveFetch(options);
  const WebSocketImpl = resolveWebSocket(options);
  const http = createHttp({ baseUrl, fetchImpl });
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
    health: () => http.health(),
    version: () => http.version(),
    devices: () => http.devices(),
    discover: () => http.discover(),
    capabilities: (deviceId) => http.capabilities(deviceId),
    deviceStatus: (deviceId) => http.deviceStatus(deviceId),
    jobs: (kind) => http.jobs(kind),
    job: (kind, jobId) => http.job(kind, jobId),
    pages: (jobId) => http.pages(jobId),
    page: (jobId, pageId) => http.pageBlob(jobId, pageId),
    scan: submitScan,
    print: submitPrint,
    cancel: (kind, jobId) => http.cancel(kind, jobId),
    deleteJob: (kind, jobId) => http.deleteJob(kind, jobId),
    resumePrint: (jobId) => http.resumePrint(jobId),
    printTracking: (jobId) => http.printTracking(jobId),
    watch: (onEvent, onState) =>
      createWatcher(
        { baseUrl, WebSocketImpl },
        { onEvent, onState, http },
      ),
  };
}
