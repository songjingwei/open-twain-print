import { describe, expect, it, vi } from "vitest";
import { createHttp } from "./http.js";

describe("http client", () => {
  it("loads the requested number of mock marking pages as a protected PDF", async () => {
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876/",
      console: true,
      fetchImpl: async (url, init) => {
        expect(url).toBe("http://127.0.0.1:19876/api/v1/mock/marks.pdf?pages=4");
        expect(new Headers(init?.headers).get("X-OTP-Console")).toBe("1");
        return new Response("%PDF-1.4", { headers: { "Content-Type": "application/pdf" } });
      },
    });
    const pdf = await http.mockMarksPdf(4);
    expect(pdf.type).toBe("application/pdf");
    expect(await pdf.text()).toBe("%PDF-1.4");
  });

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

  it("preserves source-specific scanner capabilities from the Agent", async () => {
    const scanSources = [
      { paperSource: "flatbed", dpi: [600], colorModes: ["blackWhite"] },
      { paperSource: "feeder", dpi: [300], colorModes: ["color"] },
    ];
    const http = createHttp({
      baseUrl: "", console: true,
      fetchImpl: async (url) => {
        expect(url).toBe("/api/v1/devices/naps2-wia-device/capabilities");
        return Response.json({ dpi: [300, 600], colorModes: ["color", "blackWhite"],
          paperSources: ["flatbed", "feeder"], pageSizes: ["A4"], formats: ["jpeg"], scanSources });
      },
    });
    const capabilities = await http.capabilities("naps2-wia-device");
    expect(capabilities.scanSources).toEqual(scanSources);
  });

  it("forwards an explicit scanner's native options without adding Mock fields", async () => {
    const http = createHttp({
      baseUrl: "", console: true,
      fetchImpl: async (url, init) => {
        expect(url).toBe("/api/v1/scan/jobs");
        expect(JSON.parse(String(init?.body))).toEqual({
          deviceId: "naps2-wia-device",
          options: {
            dpi: 600, colorMode: "blackWhite", paperSource: "flatbed",
            pageSize: { name: "A4" }, format: "jpeg", jpegQuality: 91,
          },
        });
        return Response.json({ jobId: "scan-1", deviceId: "naps2-wia-device", status: "accepted" }, { status: 202 });
      },
    });
    const job = await http.scanJob({
      deviceId: "naps2-wia-device", dpi: 600, colorMode: "blackWhite", paperSource: "flatbed",
      pageSize: "A4", format: "jpeg", jpegQuality: 91,
    }, "scan-key");
    expect(job.kind).toBe("scan");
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

  it("does not attach console header to health", async () => {
    const fetchImpl = vi.fn(async (_url: RequestInfo | URL, init?: RequestInit) => {
      expect(new Headers(init?.headers).has("X-OTP-Console")).toBe(false);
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
      expect.objectContaining({ credentials: "omit", redirect: "error", cache: "no-store" }),
    );
  });
});
