import { describe, expect, it, vi } from "vitest";
import { createClient } from "./client.js";
import type { Device } from "./index.js";

describe("createClient", () => {
  it("retains device discovery metadata and accepts the legacy list shape", async () => {
    const queue: Device = {
      deviceId: "windows-1", name: "Office printer", status: "offline",
      canScan: false, canPrint: false, discoveryOnly: true,
      connectionType: "network", protocol: "ipp", manufacturer: "Example",
      model: "Laser", driverName: "IPP Class Driver",
    };
    const legacy: Device = { deviceId: "mock-01", name: "Mock", status: "online" };
    const fetchImpl: typeof fetch = async (url, init) => {
      expect(new Headers(init?.headers).get("X-OTP-Console")).toBe("1");
      if (init?.method === "POST") {
        expect(url).toBe("/api/v1/devices/discover");
        return Response.json([queue, legacy]);
      }
      expect(url).toBe("/api/v1/devices");
      return Response.json([legacy]);
    };

    const client = createClient({ fetch: fetchImpl });
    await expect(client.discover()).resolves.toEqual([queue, legacy]);
    await expect(client.devices()).resolves.toEqual([legacy]);
  });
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
