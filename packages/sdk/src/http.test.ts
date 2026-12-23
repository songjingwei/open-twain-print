import { afterEach, describe, expect, it, vi } from "vitest";
import { OtpError } from "./errors.js";
import { createHttp } from "./http.js";
import { INTERNAL_HTTP_TIMEOUT_MS } from "./internal-fetch.js";

describe("http client", () => {
  it("sends console header and idempotency key for scan", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/scan/jobs")) {
        expect(init?.method).toBe("POST");
        const headers = new Headers(init?.headers);
        expect(headers.get("X-OTP-Console")).toBe("1");
        expect(headers.get("Idempotency-Key")).toBe("dup-key");
        const body = JSON.parse(String(init?.body));
        expect(body.deviceId).toBe("mock-01");
        expect(body.options.mockPages).toBe(3);
        return new Response(
          JSON.stringify({
            jobId: "scan-1",
            kind: "scan",
            deviceId: "mock-01",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "2026-03-22T08:00:00.000Z",
          }),
          { status: 202 },
        );
      }
      throw new Error(`unexpected fetch ${url}`);
    });

    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });

    const job = await http.scanJob({}, "dup-key");
    expect(job.jobId).toBe("scan-1");
    expect(job.createdAt).toBe("2026-03-22T08:00:00.000Z");
    expect(fetchImpl).toHaveBeenCalledTimes(1);
  });

  it("fills scan and print defaults for empty options", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/scan/jobs")) {
        const body = JSON.parse(String(init?.body));
        expect(body.options).toMatchObject({
          dpi: 300,
          colorMode: "grayscale",
          paperSource: "feeder",
          format: "jpeg",
          pageSize: { name: "A4" },
          mockPages: 3,
        });
        return new Response(
          JSON.stringify({
            jobId: "s",
            kind: "scan",
            deviceId: "mock-01",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 202 },
        );
      }
      if (url.endsWith("/api/v1/print/jobs")) {
        const form = init?.body as FormData;
        const metadata = JSON.parse(String(form.get("metadata")));
        expect(metadata.options).toMatchObject({
          paperTray: "byPassTray",
          mediaSize: { widthMm: 210, heightMm: 297 },
          scaling: "none",
          offsetMm: { x: 0, y: 0 },
          copies: 1,
          duplex: false,
          color: true,
        });
        expect(form.get("metadata")).toBeTypeOf("string");
        return new Response(
          JSON.stringify({
            jobId: "p",
            kind: "print",
            deviceId: "mock-01",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 202 },
        );
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await http.scanJob({}, "k1");
    await http.printJob(new Blob(["pdf"]), {}, "k2");
  });

  it("omits mockPages when deviceId is explicit; keeps legacy default mock-01", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/scan/jobs")) {
        const body = JSON.parse(String(init?.body));
        expect(body.deviceId).toBe("mock-02");
        expect(body.options.mockPages).toBeUndefined();
        expect(body.options.mockScenario).toBe("jam");
        expect(body.options.mockFaultPage).toBe(2);
        return new Response(
          JSON.stringify({
            jobId: "s2",
            kind: "scan",
            deviceId: "mock-02",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 202 },
        );
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await http.scanJob(
      {
        deviceId: "mock-02",
        mockScenario: "jam",
        mockFaultPage: 2,
      },
      "k",
    );
  });

  it("posts print resume and returns job snapshot", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/print/jobs/job-print-1/resume")) {
        expect(init?.method).toBe("POST");
        const headers = new Headers(init?.headers);
        expect(headers.get("X-OTP-Console")).toBe("1");
        return new Response(
          JSON.stringify({
            jobId: "job-print-1",
            deviceId: "mock-01",
            status: "running",
            revision: 4,
            pageCount: 0,
            createdAt: "t",
            errorCode: null,
          }),
          { status: 200 },
        );
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    const job = await http.resumePrint("job-print-1");
    expect(job.kind).toBe("print");
    expect(job.status).toBe("running");
    expect(job.errorCode).toBeNull();
  });

  it("forwards print mockScenario in options and deviceId on metadata top level", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      if (String(input).endsWith("/api/v1/print/jobs")) {
        const form = init?.body as FormData;
        const metadata = JSON.parse(String(form.get("metadata")));
        expect(metadata.deviceId).toBe("mock-02");
        expect(metadata.options.mockScenario).toBe("outOfPaper");
        expect(metadata.options).not.toHaveProperty("deviceId");
        return new Response(
          JSON.stringify({
            jobId: "p",
            kind: "print",
            deviceId: "mock-02",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 202 },
        );
      }
      throw new Error(String(input));
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await http.printJob(
      new Blob(["pdf"]),
      { deviceId: "mock-02", mockScenario: "outOfPaper" },
      "k",
    );
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lookupPrintJob posts lookup with idempotency key and no body", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/print/jobs/lookup")) {
        expect(init?.method).toBe("POST");
        expect(init?.body).toBeUndefined();
        const headers = new Headers(init?.headers);
        expect(headers.get("Idempotency-Key")).toBe("print-key-1");
        expect(headers.get("X-OTP-Console")).toBe("1");
        return new Response(
          JSON.stringify({
            jobId: "job-print-lookup",
            kind: "print",
            deviceId: "mock-01",
            status: "running",
            revision: 2,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 200 },
        );
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    const job = await http.lookupPrintJob("print-key-1");
    expect(job.jobId).toBe("job-print-lookup");
    expect(job.kind).toBe("print");
  });

  it("lookupPrintJob throws OtpError job.notFound on 404", async () => {
    const fetchImpl = vi.fn(async () => {
      return new Response(
        JSON.stringify({ error: { code: "job.notFound", message: "missing" } }),
        { status: 404 },
      );
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await expect(http.lookupPrintJob("gone")).rejects.toMatchObject({
      code: "job.notFound",
      status: 404,
    } satisfies Partial<OtpError>);
  });

  it("probeHealth throws OtpError on 401", async () => {
    const fetchImpl = vi.fn(async () => {
      return new Response(
        JSON.stringify({ error: { code: "auth.missing", message: "no" } }),
        { status: 401 },
      );
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await expect(http.probeHealth()).rejects.toMatchObject({
      code: "auth.missing",
      status: 401,
    } satisfies Partial<OtpError>);
  });

  it("probeHealth rejects when fetch never settles", async () => {
    vi.useFakeTimers();
    const fetchImpl = vi.fn(
      (_input: RequestInfo, init?: RequestInit) =>
        new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => {
            reject(new DOMException("aborted", "AbortError"));
          });
        }),
    );
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    const pending = http.probeHealth();
    const assertion = expect(pending).rejects.toBeDefined();
    await vi.advanceTimersByTimeAsync(INTERNAL_HTTP_TIMEOUT_MS + 1);
    await assertion;
  });

  it("probeHealth rejects when response body json never completes", async () => {
    vi.useFakeTimers();
    const fetchImpl = vi.fn(async (_input: RequestInfo, init?: RequestInit) => {
      return new Response(
        new ReadableStream({
          start(controller) {
            init?.signal?.addEventListener("abort", () => controller.close());
            controller.enqueue(new TextEncoder().encode("{\"status\":"));
          },
        }),
        { status: 200, headers: { "Content-Type": "application/json" } },
      );
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    const pending = http.probeHealth();
    const assertion = expect(pending).rejects.toBeDefined();
    await vi.advanceTimersByTimeAsync(INTERNAL_HTTP_TIMEOUT_MS + 1);
    await assertion;
  });

  it("wsTicket uses deadline-bounded fetch with signal", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/auth/ws-ticket")) {
        expect(init?.method).toBe("POST");
        expect(init?.signal).toBeDefined();
        return new Response(JSON.stringify({ ticket: "t1" }), { status: 200 });
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    expect(await http.wsTicket()).toBe("t1");
  });

  it("wsTicket rejects when ticket json never completes", async () => {
    vi.useFakeTimers();
    const fetchImpl = vi.fn(async (_input: RequestInfo, init?: RequestInit) => {
      return new Response(
        new ReadableStream({
          start(controller) {
            init?.signal?.addEventListener("abort", () => controller.close());
            controller.enqueue(new TextEncoder().encode("{\"ticket\":"));
          },
        }),
        { status: 200, headers: { "Content-Type": "application/json" } },
      );
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    const pending = http.wsTicket();
    const assertion = expect(pending).rejects.toBeDefined();
    await vi.advanceTimersByTimeAsync(INTERNAL_HTTP_TIMEOUT_MS + 1);
    await assertion;
  });

  it("does not attach console header to health", async () => {
    const fetchImpl = vi.fn(async () => {
      return new Response(JSON.stringify({ status: "ok", mode: "mock" }), {
        status: 200,
      });
    });
    const http = createHttp({
      baseUrl: "",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    await http.health();
    expect(fetchImpl).toHaveBeenCalledWith(
      expect.stringContaining("/api/v1/health"),
    );
  });
});
