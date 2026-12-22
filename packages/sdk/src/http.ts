import { OtpError } from "./errors.js";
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

function normalizeScanOptions(options: ScanOptions): Record<string, unknown> {
  const { pageSize: pageSizeIn, mockPages: mockPagesIn, ...rest } = options;
  const pageSize =
    pageSizeIn === undefined
      ? { name: "A4" }
      : typeof pageSizeIn === "string"
        ? { name: pageSizeIn }
        : pageSizeIn;
  return {
    dpi: 300,
    colorMode: "grayscale",
    paperSource: "feeder",
    format: "jpeg",
    jpegQuality: 85,
    ...rest,
    pageSize,
    mockPages: mockPagesIn ?? 3,
  };
}

function normalizePrintOptions(options: PrintOptions): Record<string, unknown> {
  return {
    paperTray: "byPassTray",
    mediaSize: { widthMm: 210, heightMm: 297 },
    scaling: "none",
    offsetMm: { x: 0, y: 0 },
    copies: 1,
    duplex: false,
    color: true,
    ...options,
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

function jobFromWire(kind: Kind, row: Job): Job {
  return row.kind ? row : { ...row, kind };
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
      const row = await readJson<Omit<Job, "kind">>(response);
      return { ...row, kind };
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
      const body = {
        deviceId: MOCK_DEVICE_ID,
        options: normalizeScanOptions(options),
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
      const metadata = {
        deviceId: MOCK_DEVICE_ID,
        options: normalizePrintOptions(options),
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
      const row = await readJson<Omit<Job, "kind">>(response);
      return { ...row, kind };
    },

    async wsTicket(): Promise<string> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/auth/ws-ticket`),
        {
          method: "POST",
          headers: protectedHeaders(runtime),
        },
      );
      const body = await readJson<{ ticket: string }>(response);
      return body.ticket;
    },

    async probeHealth(): Promise<boolean> {
      try {
        await this.health();
        return true;
      } catch {
        return false;
      }
    },
  };
}

export type HttpClient = ReturnType<typeof createHttp>;

export { API_PREFIX, MOCK_DEVICE_ID };
