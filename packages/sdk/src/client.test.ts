import { describe, expect, it, vi } from "vitest";
import { createClient } from "./client.js";

describe("createClient", () => {
  it("sends X-OTP-Console by default on protected routes", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/devices")) {
        const headers = new Headers(init?.headers);
        expect(headers.get("X-OTP-Console")).toBe("1");
        return new Response(JSON.stringify([]), { status: 200 });
      }
      if (url.endsWith("/api/v1/auth/ws-ticket")) {
        const headers = new Headers(init?.headers);
        expect(headers.get("X-OTP-Console")).toBe("1");
        return new Response(JSON.stringify({ ticket: "t" }), { status: 200 });
      }
      throw new Error(`unexpected ${url}`);
    });

    const client = createClient({
      baseUrl: "http://127.0.0.1:19876",
      fetch: fetchImpl as typeof fetch,
    });
    await client.devices();

    const fetchImplNoConsole = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      if (String(input).endsWith("/api/v1/devices")) {
        const headers = new Headers(init?.headers);
        expect(headers.get("X-OTP-Console")).toBeNull();
        return new Response(JSON.stringify([]), { status: 200 });
      }
      throw new Error("unexpected");
    });
    const external = createClient({
      baseUrl: "http://127.0.0.1:19876",
      console: false,
      fetch: fetchImplNoConsole as typeof fetch,
    });
    await external.devices();
  });

  it("does not auto-retry a failed scan POST", async () => {
    let postCalls = 0;
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/scan/jobs") && init?.method === "POST") {
        postCalls += 1;
        return new Response("", { status: 500 });
      }
      throw new Error(`unexpected ${url}`);
    });

    const client = createClient({
      baseUrl: "http://127.0.0.1:19876",
      fetch: fetchImpl as typeof fetch,
    });

    await expect(client.scan({}, "same-key")).rejects.toThrow();
    expect(postCalls).toBe(1);

    await expect(client.scan({}, "same-key")).rejects.toThrow();
    expect(postCalls).toBe(2);
  });

  it("lookupPrint delegates to lookup endpoint without auto-retry", async () => {
    let lookups = 0;
    const fetchImpl = vi.fn(async (input: RequestInfo, init?: RequestInit) => {
      const url = String(input);
      if (url.endsWith("/api/v1/print/jobs/lookup")) {
        lookups += 1;
        expect(init?.method).toBe("POST");
        return new Response(
          JSON.stringify({
            jobId: "p1",
            kind: "print",
            deviceId: "mock-01",
            status: "accepted",
            revision: 1,
            pageCount: 0,
            createdAt: "t",
          }),
          { status: 200 },
        );
      }
      throw new Error(url);
    });
    const client = createClient({
      baseUrl: "http://127.0.0.1:19876",
      fetch: fetchImpl as typeof fetch,
    });
    const job = await client.lookupPrint("my-key");
    expect(job.jobId).toBe("p1");
    expect(lookups).toBe(1);
  });
});
