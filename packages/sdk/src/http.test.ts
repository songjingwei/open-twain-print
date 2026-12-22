import { describe, expect, it, vi } from "vitest";
import { createHttp } from "./http.js";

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
