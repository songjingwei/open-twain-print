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
    await expect(external.devices()).rejects.toMatchObject({ status: 401 });
    expect(fetchImplNoConsole).not.toHaveBeenCalled();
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
});
