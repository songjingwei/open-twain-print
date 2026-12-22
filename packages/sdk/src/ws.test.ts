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
});
