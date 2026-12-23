import { OtpError } from "./errors.js";
import type {
  Capabilities,
  Device,
  HealthResponse,
  Job,
  Kind,
  OriginGrant,
  PairingCode,
  Session,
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
  let session: { token: string; expires: number; controller: AbortController } | undefined;

  function invalidate() {
    const previous = session;
    session = undefined;
    previous?.controller.abort();
  }

  const request = (url: string, init: RequestInit) => runtime.fetchImpl(url, {
    ...init,
    credentials: "omit",
    redirect: "error",
    cache: "no-store",
    referrerPolicy: "same-origin",
  });

  async function fetchImpl(url: string, init: RequestInit) {
    if (runtime.console) return request(url, init);
    const current = session;
    if (!current) throw new OtpError(401, "auth.missing", "Pair with the Agent first");
    if (current.expires <= Date.now()) {
      invalidate();
      throw new OtpError(401, "auth.invalid", "Session expired");
    }
    const headers = new Headers(init.headers);
    headers.set("Authorization", `Bearer ${current.token}`);
    const response = await request(url, { ...init, headers });
    // A 403 can deny just one capability. A 401 invalidates the entire session.
    if (response.status === 401 && session === current) invalidate();
    return response;
  }

  async function manage<T>(path: string, body?: object) {
    if (!runtime.console) throw new OtpError(403, "auth.forbidden", "Console only");
    const init: RequestInit = body ? {
      method: "POST",
      headers: protectedHeaders(runtime, { "Content-Type": "application/json" }),
      body: JSON.stringify(body),
    } : { headers: protectedHeaders(runtime) };
    return readJson<T>(await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/auth/${path}`), init));
  }

  return {
    get sessionSignal() { return session?.controller.signal; },
    invalidateSession(signal: AbortSignal | undefined) {
      if (session && session.controller.signal === signal) invalidate();
    },
    business: !runtime.console,
    origins: () => manage<OriginGrant[]>("origins"),
    authorize: ({ origin, scan, print }: OriginGrant, confirm: true) =>
      manage<PairingCode>("origins", { origin, scan, print, confirm }),
    revoke: (origin: string, confirm: true) => manage<{ ok: true }>("revoke", { origin, confirm }),

    async pair(code: string): Promise<Session> {
      if (runtime.console || !runtime.baseUrl ||
          (typeof location !== "undefined" && location.protocol !== "https:")) {
        throw new OtpError(403, "auth.forbidden", "Pair from an HTTPS business site");
      }
      const response = await request(joinUrl(runtime.baseUrl, `${API_PREFIX}/auth/pair`), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ code }),
      });
      if (!response.ok) throw new OtpError(response.status, "auth.pairFailed", "Pairing failed");
      const result = await response.json().catch(() => null);
      if (!result || typeof result.accessToken !== "string" || !/^[A-Za-z0-9._~+/-]+=*$/.test(result.accessToken) ||
          typeof result.origin !== "string" || !result.origin.startsWith("https://") ||
          (typeof location !== "undefined" && result.origin !== location.origin) ||
          typeof result.scan !== "boolean" || typeof result.print !== "boolean" ||
          typeof result.expiresAt !== "string" || !Number.isFinite(Date.parse(result.expiresAt))) {
        throw new OtpError(502, "auth.invalidResponse", "Invalid pairing response");
      }
      const { origin, scan, print, expiresAt } = result;
      invalidate();
      session = { token: result.accessToken, expires: Date.parse(expiresAt), controller: new AbortController() };
      return { origin, scan, print, expiresAt };
    },
    async health(): Promise<HealthResponse> {
      const response = await fetchImpl(joinUrl(runtime.baseUrl, `${API_PREFIX}/health`), {});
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

    async mockMarksPdf(pages: number): Promise<Blob> {
      const response = await fetchImpl(
        joinUrl(runtime.baseUrl, `${API_PREFIX}/mock/marks.pdf?pages=${encodeURIComponent(pages)}`),
        { headers: protectedHeaders(runtime) },
      );
      if (!response.ok) throw await OtpError.fromResponse(response);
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
      } catch (error) {
        if (error instanceof OtpError && error.isUnauthorized()) throw error;
        return false;
      }
    },
  };
}

export type HttpClient = ReturnType<typeof createHttp>;

export { API_PREFIX, MOCK_DEVICE_ID };
