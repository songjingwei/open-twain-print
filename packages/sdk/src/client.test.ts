import { describe, expect, it, vi } from "vitest";
import { createClient } from "./client.js";
import type { Device } from "./index.js";

describe("createClient", () => {
  it("retains device discovery metadata and accepts the legacy list shape", async () => {
    const queue: Device = {
      deviceId: "windows-1", name: "Office printer", status: "online",
      canScan: false, canPrint: true, discoveryOnly: false,
      connectionType: "network", protocol: "ipp", manufacturer: "Example",
      model: "Laser", driverName: "IPP Class Driver",
    };
    const legacy: Device = { deviceId: "mock-01", name: "Mock", status: "online" };
    const fetchImpl: typeof fetch = async (url, init) => {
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

  it("rejects non-loopback baseUrl", () => {
    expect(() => createClient({ baseUrl: "https://example.com" })).toThrow();
    expect(() => createClient({ baseUrl: "http://127.0.0.1:19876/extra" })).toThrow();
    expect(() => createClient({ baseUrl: "http://127.0.0.1:19876" })).not.toThrow();
    expect(() => createClient({ baseUrl: "http://localhost:19876" })).not.toThrow();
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
