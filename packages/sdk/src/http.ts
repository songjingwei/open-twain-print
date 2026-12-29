import { OtpError } from "./errors.js";
import type {
  Capabilities,
  Device,
  HealthResponse,
  VersionResponse,
  Job,
  Kind,
  Page,
  PrintOptions,
  PrintTracking,
  ScanOptions,
} from "./types.js";

const API_PREFIX = "/api/v1";
const DEFAULT_DEVICE_ID = "mock-01";

export interface HttpRuntime {
  baseUrl: string;
  fetchImpl: typeof fetch;
}

function joinUrl(baseUrl: string, path: string): string {
  const base = baseUrl.replace(/\/$/, "");
  return `${base}${path}`;
}

function resolveDeviceId(deviceId?: string): string {
  return deviceId ?? DEFAULT_DEVICE_ID;
}

function normalizeScanOptions(
  options: ScanOptions,
): { deviceId: string; options: Record<string, unknown> } {
  const { deviceId: deviceIdIn, pageSize: pageSizeIn, ...rest } = options;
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
  const request = (url: string, init: RequestInit = {}) => runtime.fetchImpl(url, {
    ...init,
    credentials: "omit",
    redirect: "error",
    cache: "no-store",
    referrerPolicy: "same-origin",
  });

  return {
    async health(): Promise<HealthResponse> {
      const response = await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/health`));
      return readJson<HealthResponse>(response);
    },

    async version(): Promise<VersionResponse> {
      const response = await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/version`));
      return readJson<VersionResponse>(response);
    },

    async devices(): Promise<Device[]> {
      const response = await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/devices`));
      return readJson<Device[]>(response);
    },

    async discover(): Promise<Device[]> {
      const response = await request(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/devices/discover`),
        { method: "POST" },
      );
      return readJson<Device[]>(response);
    },

    async capabilities(deviceId: string): Promise<Capabilities> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/devices/${encodeURIComponent(deviceId)}/capabilities`,
        ),
      );
      return readJson<Capabilities>(response);
    },

    async deviceStatus(deviceId: string): Promise<Device> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/devices/${encodeURIComponent(deviceId)}/status`,
        ),
      );
      return readJson<Device>(response);
    },

    async jobs(kind: Kind): Promise<Job[]> {
      const response = await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/${kind}/jobs`));
      const rows = await readJson<Omit<Job, "kind">[]>(response);
      return rows.map((row) => ({ ...row, kind }));
    },

    async job(kind: Kind, jobId: string): Promise<Job> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/${kind}/jobs/${encodeURIComponent(jobId)}`,
        ),
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire(kind, row);
    },

    async pages(jobId: string): Promise<Page[]> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/scan/jobs/${encodeURIComponent(jobId)}/pages`,
        ),
      );
      return readJson<Page[]>(response);
    },

    async pageBlob(jobId: string, pageId: string): Promise<Blob> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/scan/jobs/${encodeURIComponent(jobId)}/pages/${encodeURIComponent(pageId)}`,
        ),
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
      const response = await request(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/scan/jobs`),
        {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "Idempotency-Key": idempotencyKey,
          },
          body: JSON.stringify({ deviceId, options: scanOptions }),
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
      const form = new FormData();
      form.append("metadata", JSON.stringify({ deviceId, options: printOptions }));
      form.append("pdf", pdf, "document.pdf");
      const response = await request(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/print/jobs`),
        {
          method: "POST",
          headers: { "Idempotency-Key": idempotencyKey },
          body: form,
        },
      );
      const row = await readJson<Job>(response);
      return jobFromWire("print", row);
    },

    async printTracking(jobId: string): Promise<PrintTracking> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/print/jobs/${encodeURIComponent(jobId)}/tracking`,
        ),
      );
      return readJson<PrintTracking>(response);
    },

    async resumePrint(jobId: string): Promise<Job> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/print/jobs/${encodeURIComponent(jobId)}/resume`,
        ),
        { method: "POST" },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire("print", row);
    },

    async cancel(kind: Kind, jobId: string): Promise<Job> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/${kind}/jobs/${encodeURIComponent(jobId)}`,
        ),
        { method: "DELETE" },
      );
      const row = await readJson<Omit<Job, "kind"> & { kind?: Kind }>(response);
      return jobFromWire(kind, row);
    },

    async deleteJob(kind: Kind, jobId: string): Promise<void> {
      const response = await request(
        joinUrl(
          runtime.baseUrl,
          `${API_PREFIX}/${kind}/jobs/${encodeURIComponent(jobId)}/purge`,
        ),
        { method: "POST" },
      );
      await readJson<void>(response);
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

export { API_PREFIX, DEFAULT_DEVICE_ID as MOCK_DEVICE_ID };
