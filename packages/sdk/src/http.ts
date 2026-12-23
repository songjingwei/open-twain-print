import { OtpError } from "./errors.js";
import { INTERNAL_HTTP_TIMEOUT_MS, withDeadline } from "./internal-fetch.js";
import type {
  Capabilities,
  Device,
  HealthResponse,
  Job,
  Kind,
  Page,
  PrintOptions,
  ScanOptions,
} from "./types.js";

const API_PREFIX = "/api/v1";
const MOCK_DEVICE_ID = "mock-01";

export interface HttpRuntime {
  baseUrl: string;
  console: boolean;
  fetchImpl: typeof fetch;
}

function joinUrl(baseUrl: string, path: string): string {
  const base = baseUrl.replace(/\/$/, "");
  return `${base}${path}`;
}

function resolveDeviceId(deviceId?: string): string {
  return deviceId ?? MOCK_DEVICE_ID;
}

function normalizeScanOptions(
  options: ScanOptions,
): { deviceId: string; options: Record<string, unknown> } {
  const { deviceId: deviceIdIn, pageSize: pageSizeIn, mockPages: mockPagesIn, ...rest } =
    options;
  const pageSize =
    pageSizeIn === undefined
      ? { name: "A4" }
      : typeof pageSizeIn === "string"
        ? { name: pageSizeIn }
        : pageSizeIn;
  const scanOptions: Record<string, unknown> = {
    dpi: 300,
    colorMode: "grayscale",
    paperSource: "feeder",
    format: "jpeg",
    jpegQuality: 85,
    ...rest,
    pageSize,
  };
  if (deviceIdIn === undefined) {
    scanOptions.mockPages = mockPagesIn ?? 3;
  } else if (mockPagesIn !== undefined) {
    scanOptions.mockPages = mockPagesIn;
  }
  return { deviceId: resolveDeviceId(deviceIdIn), options: scanOptions };
}

function normalizePrintOptions(
  options: PrintOptions,
): { deviceId: string; options: Record<string, unknown> } {
  const { deviceId: deviceIdIn, ...rest } = options;
  return {
    deviceId: resolveDeviceId(deviceIdIn),
    options: {
      paperTray: "byPassTray",
      mediaSize: { widthMm: 210, heightMm: 297 },
      scaling: "none",
      offsetMm: { x: 0, y: 0 },
      copies: 1,
      duplex: false,
      color: true,
      ...rest,
    },
  };
}

function protectedHeaders(
  runtime: HttpRuntime,
  extra?: HeadersInit,
): Headers {
  const headers = new Headers(extra);
  if (runtime.console) {
    headers.set("X-OTP-Console", "1");
  }
  return headers;
}

async function readJson<T>(response: Response): Promise<T> {
  if (!response.ok) {
    throw await OtpError.fromResponse(response);
  }
  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

function jobFromWire(
  kind: Kind,
  row: Omit<Job, "kind"> & { kind?: Kind },
): Job {
  return row.kind ? (row as Job) : { ...row, kind };
}

export function createHttp(runtime: HttpRuntime) {
  const { fetchImpl } = runtime;

  return {
    async health(): Promise<HealthResponse> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/health`),
      );
      return readJson<HealthResponse>(response);
    },

    async devices(): Promise<Device[]> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/devices`),
        { headers: protectedHeaders(runtime) },
      );
      return readJson<Device[]>(response);
    },

    async discover(): Promise<Device[]> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/devices/discover`),
        {
          method: "POST",
          headers: protectedHeaders(runtime),
        },
      );
      return readJson<Device[]>(response);
    },

    async capabilities(deviceId: string): Promise<Capabilities> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/devices/${encodeURIComponent(deviceId)}/capabilities`,
        ),
        { headers: protectedHeaders(runtime) },
      );
      return readJson<Capabilities>(response);
    },

    async jobs(kind: Kind): Promise<Job[]> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/${kind}/jobs`),
        { headers: protectedHeaders(runtime) },
      );
      const rows = await readJson<Omit<Job, "kind">[]>(response);
      return rows.map((row) => ({ ...row, kind }));
    },

    async job(kind: Kind, jobId: string): Promise<Job> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/${kind}/jobs/${encodeURIComponent(jobId)}`,
        ),
        { headers: protectedHeaders(runtime) },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire(kind, row);
    },

    async pages(jobId: string): Promise<Page[]> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/scan/jobs/${encodeURIComponent(jobId)}/pages`,
        ),
        { headers: protectedHeaders(runtime) },
      );
      return readJson<Page[]>(response);
    },

    async pageBlob(jobId: string, pageId: string): Promise<Blob> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/scan/jobs/${encodeURIComponent(jobId)}/pages/${encodeURIComponent(pageId)}`,
        ),
        { headers: protectedHeaders(runtime) },
      );
      if (!response.ok) {
        throw await OtpError.fromResponse(response);
      }
      return response.blob();
    },

    async scanJob(
      options: ScanOptions,
      idempotencyKey: string,
    ): Promise<Job> {
      const { deviceId, options: scanOptions } = normalizeScanOptions(options);
      const body = {
        deviceId,
        options: scanOptions,
      };
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/scan/jobs`),
        {
          method: "POST",
          headers: protectedHeaders(runtime, {
            "Content-Type": "application/json",
            "Idempotency-Key": idempotencyKey,
          }),
          body: JSON.stringify(body),
        },
      );
      const row = await readJson<Job>(response);
      return jobFromWire("scan", row);
    },

    async printJob(
      pdf: Blob,
      options: PrintOptions,
      idempotencyKey: string,
    ): Promise<Job> {
      const { deviceId, options: printOptions } = normalizePrintOptions(options);
      const metadata = {
        deviceId,
        options: printOptions,
      };
      const form = new FormData();
      form.append("metadata", JSON.stringify(metadata));
      form.append("pdf", pdf, "document.pdf");
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/print/jobs`),
        {
          method: "POST",
          headers: protectedHeaders(runtime, {
            "Idempotency-Key": idempotencyKey,
          }),
          body: form,
        },
      );
      const row = await readJson<Job>(response);
      return jobFromWire("print", row);
    },

    async resumePrint(jobId: string): Promise<Job> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/print/jobs/${encodeURIComponent(jobId)}/resume`,
        ),
        {
          method: "POST",
          headers: protectedHeaders(runtime),
        },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire("print", row);
    },

    async cancel(kind: Kind, jobId: string): Promise<Job> {
      const response = await fetchImpl(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/${kind}/jobs/${encodeURIComponent(jobId)}`,
        ),
        {
          method: "DELETE",
          headers: protectedHeaders(runtime),
        },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire(kind, row);
    },

    /** Watcher connect only; whole exchange is deadline-bounded (fetch + JSON). */
    async wsTicket(signal?: AbortSignal): Promise<string> {
      return withDeadline(
        async (deadlineSignal) => {
          const response = await fetchImpl(
            joinUrl(runtime.baseUrl, `${API_PREFIX}/auth/ws-ticket`),
            {
              method: "POST",
              headers: protectedHeaders(runtime),
              signal: deadlineSignal,
            },
          );
          const body = await readJson<{ ticket: string }>(response);
          return body.ticket;
        },
        INTERNAL_HTTP_TIMEOUT_MS,
        signal,
      );
    },

    async lookupPrintJob(idempotencyKey: string): Promise<Job> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/print/jobs/lookup`),
        {
          method: "POST",
          headers: protectedHeaders(runtime, {
            "Idempotency-Key": idempotencyKey,
          }),
        },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire("print", row);
    },

    /** Watcher recover only; throws OtpError (e.g. 401/403); other failures propagate. */
    async probeHealth(signal?: AbortSignal): Promise<void> {
      await withDeadline(
        async (deadlineSignal) => {
          const response = await fetchImpl(
            joinUrl(runtime.baseUrl, `${API_PREFIX}/health`),
            { signal: deadlineSignal },
          );
          await readJson<HealthResponse>(response);
        },
        INTERNAL_HTTP_TIMEOUT_MS,
        signal,
      );
    },
  };
}

export type HttpClient = ReturnType<typeof createHttp>;

export { API_PREFIX, MOCK_DEVICE_ID };
