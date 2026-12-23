import { afterEach, describe, expect, it, vi } from "vitest";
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

  constructor(_url: string) {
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

  removeEventListener(type: string, listener: Listener) {
    const list = this.listeners.get(type) ?? [];
    this.listeners.set(
      type,
      list.filter((l) => l !== listener),
    );
  }

  send(data: string) {
    this.sent.push(data);
  }

  close() {
    this.readyState = MockWebSocket.CLOSED;
    this.emit("close", {});
  }

  emit(type: string, event: { data?: string }) {
    for (const listener of this.listeners.get(type) ?? []) {
      listener(event);
    }
  }
}

describe("ws watcher", () => {
  afterEach(() => {
    MockWebSocket.instances = [];
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  function stubBrowserWake() {
    vi.stubGlobal("window", new EventTarget());
    vi.stubGlobal("document", {
      visibilityState: "visible",
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
    });
  }

  function ticketFetch() {
    let n = 0;
    return vi.fn(async (input: RequestInfo) => {
      const url = String(input);
      if (url.includes("/api/v1/health")) {
        return new Response(JSON.stringify({ status: "ok" }), { status: 200 });
      }
      if (url.includes("/auth/ws-ticket")) {
        n += 1;
        return new Response(JSON.stringify({ ticket: `ticket-${n}` }), {
          status: 200,
        });
      }
      throw new Error(url);
    });
  }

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
      expect(states).toContain("degraded");
    });

    expect(fetchImpl).toHaveBeenCalledTimes(1);
    stop();
  });

  it("recover after wake issues ping and re-notifies connected on pong", async () => {
    vi.useFakeTimers();
    const fetchImpl = ticketFetch();
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    stubBrowserWake();

    const states: string[] = [];
    const stop = createWatcher(
      {
        baseUrl: "http://127.0.0.1:19876",
        WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      },
      {
        http,
        onEvent: () => undefined,
        onState: (state) => states.push(state),
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });
    const socket = MockWebSocket.instances[0]!;
    socket.emit("message", { data: JSON.stringify({ type: "ready" }) });
    states.length = 0;

    window.dispatchEvent(new Event("focus"));
    await vi.advanceTimersByTimeAsync(80);

    expect(socket.sent.some((s) => JSON.parse(s).type === "ping")).toBe(true);
    socket.emit("message", { data: JSON.stringify({ type: "pong" }) });
    await vi.waitFor(() => {
      expect(states).toContain("connected");
    });

    stop();
  });

  it("coalesces duplicate wake probes into one recover run", async () => {
    vi.useFakeTimers();
    const fetchImpl = ticketFetch();
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    stubBrowserWake();

    const stop = createWatcher(
      {
        baseUrl: "http://127.0.0.1:19876",
        WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      },
      {
        http,
        onEvent: () => undefined,
        onState: () => undefined,
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });
    const socket = MockWebSocket.instances[0]!;
    socket.emit("message", { data: JSON.stringify({ type: "ready" }) });

    const healthBefore = fetchImpl.mock.calls.filter((c) =>
      String(c[0]).includes("/health"),
    ).length;
    window.dispatchEvent(new Event("focus"));
    window.dispatchEvent(new Event("focus"));
    window.dispatchEvent(new Event("focus"));
    await vi.advanceTimersByTimeAsync(80);
    socket.emit("message", { data: JSON.stringify({ type: "pong" }) });

    const healthAfter = fetchImpl.mock.calls.filter((c) =>
      String(c[0]).includes("/health"),
    ).length;
    expect(healthAfter - healthBefore).toBe(1);
    stop();
  });

  it("stale pong probe timeout does not affect a newer socket", async () => {
    vi.useFakeTimers();
    const fetchImpl = ticketFetch();
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    stubBrowserWake();

    const stop = createWatcher(
      {
        baseUrl: "http://127.0.0.1:19876",
        WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      },
      {
        http,
        onEvent: () => undefined,
        onState: () => undefined,
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });
    const socket1 = MockWebSocket.instances[0]!;
    socket1.emit("message", { data: JSON.stringify({ type: "ready" }) });

    window.dispatchEvent(new Event("focus"));
    await vi.advanceTimersByTimeAsync(80);

    socket1.close();
    await vi.advanceTimersByTimeAsync(30_000);

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBeGreaterThan(1);
    });
    const socket2 = MockWebSocket.instances.at(-1)!;
    socket2.emit("message", { data: JSON.stringify({ type: "ready" }) });

    await vi.advanceTimersByTimeAsync(10_000);
    expect(socket2.readyState).toBe(MockWebSocket.OPEN);

    stop();
  });

  it("recover probe 401 halts reconnect and does not issue another ws-ticket", async () => {
    vi.useFakeTimers();
    let ticketCalls = 0;
    const fetchImpl = vi.fn(async (input: RequestInfo) => {
      const url = String(input);
      if (url.includes("/api/v1/health")) {
        return new Response(
          JSON.stringify({ error: { code: "auth.forbidden", message: "nope" } }),
          { status: 403 },
        );
      }
      if (url.includes("/auth/ws-ticket")) {
        ticketCalls += 1;
        return new Response(JSON.stringify({ ticket: "t" }), { status: 200 });
      }
      throw new Error(url);
    });
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    stubBrowserWake();

    const states: string[] = [];
    const stop = createWatcher(
      {
        baseUrl: "http://127.0.0.1:19876",
        WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      },
      {
        http,
        onEvent: () => undefined,
        onState: (state) => states.push(state),
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });
    const socket = MockWebSocket.instances[0]!;
    socket.emit("message", { data: JSON.stringify({ type: "ready" }) });

    const ticketsBeforeWake = ticketCalls;
    window.dispatchEvent(new Event("focus"));
    await vi.advanceTimersByTimeAsync(80);
    await vi.waitFor(() => {
      expect(states).toContain("degraded");
    });

    expect(ticketCalls).toBe(ticketsBeforeWake);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(ticketCalls).toBe(ticketsBeforeWake);
    expect(MockWebSocket.instances.length).toBe(1);

    stop();
  });

  it("after disconnect emits ready again for HTTP reconciliation", async () => {
    vi.useFakeTimers();
    const fetchImpl = ticketFetch();
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      console: true,
      fetchImpl: fetchImpl as typeof fetch,
    });
    stubBrowserWake();

    const states: string[] = [];
    const stop = createWatcher(
      {
        baseUrl: "http://127.0.0.1:19876",
        WebSocketImpl: MockWebSocket as unknown as typeof WebSocket,
      },
      {
        http,
        onEvent: () => undefined,
        onState: (state) => states.push(state),
      },
    );

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBe(1);
    });
    MockWebSocket.instances[0]!.emit("message", {
      data: JSON.stringify({ type: "ready" }),
    });
    expect(states).toContain("connected");

    MockWebSocket.instances[0]!.close();
    await vi.advanceTimersByTimeAsync(30_000);

    await vi.waitFor(() => {
      expect(MockWebSocket.instances.length).toBeGreaterThan(1);
    });
    const socket2 = MockWebSocket.instances.at(-1)!;
    socket2.emit("message", { data: JSON.stringify({ type: "ready" }) });

    const connectedCount = states.filter((s) => s === "connected").length;
    expect(connectedCount).toBeGreaterThanOrEqual(2);

    stop();
  });
});
