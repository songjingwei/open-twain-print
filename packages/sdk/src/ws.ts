import { OtpError } from "./errors.js";
import type { HttpClient } from "./http.js";
import { API_PREFIX } from "./http.js";
import {
  isJobEvent,
  parseServerMessage,
  pongPayload,
  ticketAuthPayload,
} from "./messages.js";
import type { JobEvent, WatchState } from "./types.js";

const HEARTBEAT_INTERVAL_MS = 10_000;
const HEARTBEAT_TIMEOUT_MS = 5_000;
const AUTH_READY_TIMEOUT_MS = 15_000;
const MAX_BACKOFF_MS = 30_000;
const MAX_BUSINESS_FAILURES = 3;
const INITIAL_BACKOFF_MS = 1_000;

export interface WsRuntime {
  baseUrl: string;
  WebSocketImpl: typeof WebSocket;
}

export interface WatchOptions {
  onEvent: (event: JobEvent) => void;
  onState: (state: WatchState) => void;
  http: HttpClient;
}

function wsUrl(baseUrl: string): string {
  if (baseUrl) {
    const url = new URL(baseUrl);
    url.protocol = url.protocol === "https:" ? "wss:" : "ws:";
    url.pathname = `${API_PREFIX}/events`;
    url.search = "";
    url.hash = "";
    return url.toString();
  }
  if (typeof location === "undefined") {
    throw new Error("WebSocket URL requires baseUrl outside the browser");
  }
  const protocol = location.protocol === "https:" ? "wss:" : "ws:";
  return `${protocol}//${location.host}${API_PREFIX}/events`;
}

function jitteredDelay(attempt: number): number {
  const exp = Math.min(
    MAX_BACKOFF_MS,
    INITIAL_BACKOFF_MS * 2 ** Math.max(0, attempt - 1),
  );
  const jitter = Math.random() * exp * 0.25;
  return Math.floor(exp + jitter);
}

export function createWatcher(runtime: WsRuntime, options: WatchOptions) {
  let stopped = false;
  let socket: WebSocket | null = null;
  let reconnectAttempt = 0;
  let connectGeneration = 0;
  let heartbeatTimer: ReturnType<typeof setInterval> | null = null;
  let heartbeatTimeout: ReturnType<typeof setTimeout> | null = null;
  let reconnectTimer: ReturnType<typeof setTimeout> | null = null;
  let authReadyTimer: ReturnType<typeof setTimeout> | null = null;
  let recoverProbeTimer: ReturnType<typeof setTimeout> | null = null;
  let awaitingPong = false;
  let missedHeartbeats = 0;
  let sessionReady = false;
  const sessionSignal = options.http.sessionSignal;
  let recoverScheduled = false;

  const clearHeartbeat = () => {
    if (heartbeatTimer) {
      clearInterval(heartbeatTimer);
      heartbeatTimer = null;
    }
    if (heartbeatTimeout) {
      clearTimeout(heartbeatTimeout);
      heartbeatTimeout = null;
    }
    awaitingPong = false;
    missedHeartbeats = 0;
  };

  const clearReconnect = () => {
    if (reconnectTimer) {
      clearTimeout(reconnectTimer);
      reconnectTimer = null;
    }
  };

  const clearAuthReadyTimer = () => {
    if (authReadyTimer) {
      clearTimeout(authReadyTimer);
      authReadyTimer = null;
    }
  };

  const clearRecoverProbeTimer = () => {
    if (recoverProbeTimer) {
      clearTimeout(recoverProbeTimer);
      recoverProbeTimer = null;
    }
  };

  const setState = (state: WatchState) => {
    if (!stopped) {
      options.onState(state);
    }
  };

  const closeActiveSocket = () => {
    const active = socket;
    socket = null;
    sessionReady = false;
    clearAuthReadyTimer();
    clearHeartbeat();
    if (active) {
      try {
        active.close();
      } catch {
        // ignore
      }
    }
  };

  const verifyPong = (target: WebSocket): Promise<boolean> => {
    return new Promise((resolve) => {
      let settled = false;
      const finish = (ok: boolean) => {
        if (settled) {
          return;
        }
        settled = true;
        clearTimeout(timer);
        target.removeEventListener("message", onMessage);
        resolve(ok);
      };
      const onMessage = (event: MessageEvent) => {
        const raw = typeof event.data === "string" ? event.data : "";
        const message = parseServerMessage(raw);
        if (message?.type === "pong") {
          finish(true);
        }
      };
      target.addEventListener("message", onMessage);
      const timer = setTimeout(() => finish(false), HEARTBEAT_TIMEOUT_MS);
      if (target.readyState === WebSocket.OPEN) {
        target.send(JSON.stringify({ type: "ping" }));
      } else {
        finish(false);
      }
    });
  };

  const failHeartbeat = () => {
    closeActiveSocket();
    scheduleReconnect();
  };

  const finish = (state: "unauthorized" | "disconnected") => {
    if (stopped) return;
    stop();
    options.onState(state);
  };
  const onUnauthorized = () => finish("unauthorized");

  const scheduleReconnect = () => {
    if (stopped) return;
    clearReconnect();
    reconnectAttempt += 1;
    // Revocation can remove CORS permission, masking a refusal as a network failure.
    if (options.http.business && reconnectAttempt >= MAX_BUSINESS_FAILURES) {
      finish("disconnected");
      return;
    }
    const delay = jitteredDelay(reconnectAttempt);
    setState("degraded");
    reconnectTimer = setTimeout(() => {
      reconnectTimer = null;
      void connect();
    }, delay);
  };

  const startHeartbeat = () => {
    clearHeartbeat();
    heartbeatTimer = setInterval(() => {
      if (!socket || socket.readyState !== WebSocket.OPEN || !sessionReady) {
        return;
      }
      if (awaitingPong) {
        missedHeartbeats += 1;
        if (missedHeartbeats >= 2) {
          failHeartbeat();
        }
        return;
      }
      awaitingPong = true;
      socket.send(JSON.stringify({ type: "ping" }));
      heartbeatTimeout = setTimeout(() => {
        if (!awaitingPong) {
          return;
        }
        awaitingPong = false;
        missedHeartbeats += 1;
        if (missedHeartbeats >= 2) {
          failHeartbeat();
        }
      }, HEARTBEAT_TIMEOUT_MS);
    }, HEARTBEAT_INTERVAL_MS);
  };

  const handleMessage = (active: WebSocket, raw: string) => {
    const message = parseServerMessage(raw);
    if (!message) {
      return;
    }
    if (message.type === "ping") {
      missedHeartbeats = 0;
      if (active.readyState === WebSocket.OPEN) {
        active.send(pongPayload());
      }
      return;
    }
    if (message.type === "pong") {
      awaitingPong = false;
      missedHeartbeats = 0;
      if (heartbeatTimeout) {
        clearTimeout(heartbeatTimeout);
        heartbeatTimeout = null;
      }
      return;
    }
    if (message.type === "ready") {
      clearAuthReadyTimer();
      sessionReady = true;
      setState("connected");
      reconnectAttempt = 0;
      startHeartbeat();
      return;
    }
    if (sessionReady && isJobEvent(message)) {
      options.onEvent(message);
    }
  };

  const connect = async () => {
    if (stopped) {
      return;
    }
    const generation = ++connectGeneration;
    clearReconnect();
    closeActiveSocket();
    setState("connecting");
    let ticket: string;
    try {
      ticket = await options.http.wsTicket();
    } catch (error) {
      if (generation !== connectGeneration || stopped) {
        return;
      }
      if (error instanceof OtpError && error.isUnauthorized()) {
        onUnauthorized();
        return;
      }
      scheduleReconnect();
      return;
    }
    if (generation !== connectGeneration || stopped) {
      return;
    }
    let active: WebSocket;
    try {
      active = new runtime.WebSocketImpl(wsUrl(runtime.baseUrl));
    } catch {
      if (generation === connectGeneration) {
        scheduleReconnect();
      }
      return;
    }
    if (generation !== connectGeneration || stopped) {
      try {
        active.close();
      } catch {
        // ignore
      }
      return;
    }
    socket = active;
    sessionReady = false;

    active.addEventListener("open", () => {
      if (stopped || socket !== active || generation !== connectGeneration) {
        return;
      }
      active.send(ticketAuthPayload(ticket));
      clearAuthReadyTimer();
      authReadyTimer = setTimeout(() => {
        if (stopped || socket !== active || sessionReady) {
          return;
        }
        closeActiveSocket();
        scheduleReconnect();
      }, AUTH_READY_TIMEOUT_MS);
    });
    active.addEventListener("message", (event) => {
      if (stopped || socket !== active) {
        return;
      }
      const data = typeof event.data === "string" ? event.data : "";
      handleMessage(active, data);
    });
    active.addEventListener("close", (event) => {
      if (stopped || socket !== active) {
        return;
      }
      const wasReady = sessionReady;
      socket = null;
      sessionReady = false;
      clearAuthReadyTimer();
      clearHeartbeat();
      if (event.code === 4401) {
        if (wasReady) options.http.invalidateSession(sessionSignal);
        onUnauthorized();
      } else scheduleReconnect();
    });
    active.addEventListener("error", () => {
      if (stopped || socket !== active) {
        return;
      }
      clearHeartbeat();
    });
  };

  const runRecoverProbe = async () => {
    if (stopped) return;
    try {
      const ok = await options.http.probeHealth().catch(() => {
        onUnauthorized();
        return false;
      });
      if (stopped) {
        return;
      }
      if (!ok) {
        setState("degraded");
        scheduleReconnect();
        return;
      }
      const active = socket;
      if (
        active &&
        active.readyState === WebSocket.OPEN &&
        sessionReady
      ) {
        const pongOk = await verifyPong(active);
        if (stopped || active !== socket) {
          return;
        }
        if (pongOk) {
          setState("connected");
          reconnectAttempt = 0;
          return;
        }
      }
      if (!options.http.business) reconnectAttempt = 0;
      void connect();
    } finally {
      recoverScheduled = false;
    }
  };

  const scheduleRecoverProbe = () => {
    if (stopped || recoverScheduled) {
      return;
    }
    recoverScheduled = true;
    clearRecoverProbeTimer();
    recoverProbeTimer = setTimeout(() => {
      recoverProbeTimer = null;
      void runRecoverProbe();
    }, 80);
  };

  const onVisibility = () => {
    if (typeof document === "undefined") {
      return;
    }
    if (document.visibilityState === "visible") {
      scheduleRecoverProbe();
    }
  };

  const onWindowFocus = () => {
    scheduleRecoverProbe();
  };

  const onPageShow = (event: PageTransitionEvent) => {
    if (event.persisted) {
      scheduleRecoverProbe();
    }
  };

  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", onVisibility);
  }
  if (typeof window !== "undefined") {
    window.addEventListener("focus", onWindowFocus);
    window.addEventListener("pageshow", onPageShow);
  }

  const stop = () => {
    stopped = true;
    sessionSignal?.removeEventListener("abort", onUnauthorized);
    connectGeneration += 1;
    recoverScheduled = false;
    clearHeartbeat();
    clearReconnect();
    clearAuthReadyTimer();
    clearRecoverProbeTimer();
    if (typeof document !== "undefined") {
      document.removeEventListener("visibilitychange", onVisibility);
    }
    if (typeof window !== "undefined") {
      window.removeEventListener("focus", onWindowFocus);
      window.removeEventListener("pageshow", onPageShow);
    }
    closeActiveSocket();
  };

  sessionSignal?.addEventListener("abort", onUnauthorized);
  void connect();
  return stop;
}
