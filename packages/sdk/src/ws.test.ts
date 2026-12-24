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

  it("connects directly and forwards job events after ready", async () => {
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      fetchImpl: vi.fn() as unknown as typeof fetch,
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
    expect(socket.url).toBe("ws://127.0.0.1:19876/api/v1/events");
    expect(socket.sent).toEqual([]);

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

  it("schedules reconnect after socket close", async () => {
    vi.useFakeTimers();
    const http = createHttp({
      baseUrl: "http://127.0.0.1:19876",
      fetchImpl: vi.fn() as unknown as typeof fetch,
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

    await vi.advanceTimersByTimeAsync(0);
    expect(MockWebSocket.instances).toHaveLength(1);
    MockWebSocket.instances[0]!.emit("close", {});
    expect(states.at(-1)).toBe("degraded");

    await vi.advanceTimersByTimeAsync(2000);
    expect(MockWebSocket.instances).toHaveLength(2);
    stop();
  });
});
