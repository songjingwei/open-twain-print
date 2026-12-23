import { afterEach, describe, expect, it, vi } from "vitest";
import { createClient } from "./client.js";
import { createHttp } from "./http.js";
import { createWatcher } from "./ws.js";

type Listener = (event: { data?: string }) => void;

class MockWebSocket {
  static instances: MockWebSocket[] = [];
  static OPEN = 1;
  static CLOSED = 3;
  readyState = MockWebSocket.OPEN;
  private listeners = new Map<string, Listener[]>();
  sent: string[] = [];

  constructor(readonly url: string) {
    MockWebSocket.instances.push(this);
    queueMicrotask(() => {
      this.emit("open", {});
    });
  }

  addEventListener(type: string, listener: Listener) {
    const list = this.listeners.get(type) ?? [];
    list.push(listener);
    this.listeners.set(type, list);
  }

  send(data: string) {
    this.sent.push(data);
  }

  close() {
    this.readyState = MockWebSocket.CLOSED;
    this.emit("close", {});
  }

  emit(type: string, event: { data?: string; code?: number }) {
    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }
}

describe("ws watcher", () => {
  afterEach(() => {
    MockWebSocket.instances = [];
    vi.useRealTimers();
  });

  it("authenticates with ticket and forwards job events", async () => {
    const fetchImpl = vi.fn(async (input: RequestInfo) => {
      const url = String(input);
      if (url.includes("/auth/ws-ticket")) {
        return new Response(JSON.stringify({ ticket: "ws-ticket" }), {
          status: 200,
        });
      }
      throw new Error(url);
    });

    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });

    const events: unknown[] = [];
    const states: string[] = [];
    const stop = createWatcher(
      { baseUrl: "http://127.0.0.1:19876", WebSocketImpl: MockWebSocket as unknown as typeof WebSocket },
      {
        http,
        onEvent: (event) => events.push(event),
        onState: (state) => states.push(state),
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });

    const socket = MockWebSocket.instances[0]!;
    expect(JSON.parse(socket.sent[0]!)).toEqual({ ticket: "ws-ticket" });

    socket.emit("message", {
      data: JSON.stringify({ type: "ready" }),
    });
    socket.emit("message", {
      data: JSON.stringify({
        type: "scan.jobStatusChanged",
        jobId: "scan-1",
        revision: 4,
      }),
    });

    expect(events).toHaveLength(1);
    expect(states).toContain("connected");

    stop();
    expect(socket.readyState).toBe(MockWebSocket.CLOSED);
  });

  it.each(["4401", "401", "403", "offline", "api401"])("stops business recovery on %s", async reason => {
    vi.useFakeTimers();
    const fetch = vi.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      if (String(url).endsWith("/pair")) return Response.json({
        origin: "https://school.example", accessToken: "private", expiresAt: "2035-01-01T00:00:00Z", scan: true, print: false,
      });
      expect(new Headers(init?.headers).get("Authorization")).toBe("Bearer private");
      if (reason === "offline") throw new TypeError("Failed to fetch");
      if (String(url).endsWith("/devices")) return new Response(null, { status: 401 });
      if (reason === "401" || reason === "403") return new Response(null, { status: Number(reason) });
      return Response.json({ ticket: "short-ticket" });
    });
    const client = createClient({ baseUrl: "https://127.0.0.1:19876", console: false, fetch,
      WebSocket: MockWebSocket as unknown as typeof WebSocket });
    await client.pair("code");
    const states: string[] = [];
    const stop = client.watch(() => {}, state => states.push(state));
    await vi.advanceTimersByTimeAsync(0);
    if (reason === "4401" || reason === "api401") {
      const socket = MockWebSocket.instances[0];
      expect(socket.url).toBe("wss://127.0.0.1:19876/api/v1/events");
      expect(socket.sent).toEqual(['{"ticket":"short-ticket"}']);
      socket.emit("message", { data: '{"type":"ready"}' });
      if (reason === "4401") socket.emit("close", { code: 4401 });
      else await expect(client.devices()).rejects.toMatchObject({ status: 401 });
    }
    await vi.advanceTimersByTimeAsync(120_000);
    expect(states.at(-1)).toBe(reason === "offline" ? "disconnected" : "unauthorized");
    expect(fetch.mock.calls.filter(([url]) => String(url).endsWith("/ws-ticket"))).toHaveLength(reason === "offline" ? 3 : 1);
    expect(vi.getTimerCount()).toBe(0);
    stop();
  });

  it("stops reconnecting after unauthorized ws-ticket", async () => {
    const fetchImpl = vi.fn(async () => {
      return new Response(
        JSON.stringify({ error: { code: "auth.forbidden", message: "nope" } }),
        { status: 403 },
      );
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });

    const states: string[] = [];
    const stop = createWatcher(
      { baseUrl: "http://127.0.0.1:19876", WebSocketImpl: MockWebSocket as unknown as typeof WebSocket },
      {
        http,
        onEvent: () => undefined,
        onState: (state) => states.push(state),
      },
    );

    await vi.waitFor(() => {
      expect(states).toContain("unauthorized");
    });

    expect(fetchImpl).toHaveBeenCalledTimes(1);
    stop();
  });
});
