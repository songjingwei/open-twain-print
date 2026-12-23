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
  let unauthorized = false;
  let recoverScheduled = false;
  let connectAbort: AbortController | null = null;
  let recoverAbort: AbortController | null = null;
  let pongProbeGeneration = 0;
  let cancelActivePongProbe: (() => void) | null = null;

  const cancelPongProbe = () => {
    if (cancelActivePongProbe) {
      cancelActivePongProbe();
      cancelActivePongProbe = null;
    }
  };

  const invalidatePongProbes = () => {
    pongProbeGeneration += 1;
    cancelPongProbe();
  };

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
    invalidatePongProbes();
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

  const verifyPong = (target: WebSocket, probeId: number): Promise<boolean> => {
    return new Promise((resolve) => {
      let settled = false;
      const finish = (ok: boolean) => {
        if (settled) {
          return;
        }
        settled = true;
        clearTimeout(timer);
        target.removeEventListener("message", onMessage);
        if (cancelActivePongProbe === dispose) {
          cancelActivePongProbe = null;
        }
        resolve(ok);
      };
      const dispose = () => finish(false);
      const onMessage = (event: MessageEvent) => {
        if (probeId !== pongProbeGeneration) {
          dispose();
          return;
        }
        const raw = typeof event.data === "string" ? event.data : "";
        const message = parseServerMessage(raw);
        if (message?.type === "pong") {
          finish(true);
        }
      };
      target.addEventListener("message", onMessage);
      const timer = setTimeout(() => finish(false), HEARTBEAT_TIMEOUT_MS);
      cancelActivePongProbe = dispose;
      if (
        probeId !== pongProbeGeneration ||
        target.readyState !== WebSocket.OPEN
      ) {
        finish(false);
        return;
      }
      target.send(JSON.stringify({ type: "ping" }));
    });
  };

  const failHeartbeat = () => {
    closeActiveSocket();
    scheduleReconnect();
  };

  const scheduleReconnect = () => {
    if (stopped || unauthorized) {
      return;
    }
    clearReconnect();
    reconnectAttempt += 1;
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
    if (isJobEvent(message)) {
      options.onEvent(message);
    }
  };

  const connect = async () => {
    if (stopped || unauthorized) {
      return;
    }
    const generation = ++connectGeneration;
    clearReconnect();
    closeActiveSocket();
    setState("connecting");
    if (connectAbort) {
      connectAbort.abort();
    }
    connectAbort = new AbortController();
    const connectSignal = connectAbort.signal;

    let ticket: string;
    try {
      ticket = await options.http.wsTicket(connectSignal);
    } catch (error) {
      if (
        connectSignal.aborted ||
        generation !== connectGeneration ||
        stopped
      ) {
        return;
      }
      if (error instanceof OtpError && error.isUnauthorized()) {
        unauthorized = true;
        setState("degraded");
        return;
      }
      scheduleReconnect();
      return;
    }
    if (generation !== connectGeneration || stopped || unauthorized) {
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
    if (generation !== connectGeneration || stopped || unauthorized) {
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
    active.addEventListener("close", () => {
      if (stopped || socket !== active) {
        return;
      }
      socket = null;
      sessionReady = false;
      clearAuthReadyTimer();
      clearHeartbeat();
      if (!unauthorized) {
        scheduleReconnect();
      }
    });
    active.addEventListener("error", () => {
      if (stopped || socket !== active) {
        return;
      }
      clearHeartbeat();
    });
  };

  const haltUnauthorized = () => {
    unauthorized = true;
    recoverScheduled = false;
    clearReconnect();
    clearRecoverProbeTimer();
    recoverAbort?.abort();
    recoverAbort = null;
    closeActiveSocket();
    setState("degraded");
  };

  const runRecoverProbe = async () => {
    if (stopped || unauthorized) {
      return;
    }
    if (recoverAbort) {
      recoverAbort.abort();
    }
    recoverAbort = new AbortController();
    const probeSignal = recoverAbort.signal;
    try {
      await options.http.probeHealth(probeSignal);
      if (stopped || unauthorized || probeSignal.aborted) {
        return;
      }
      const active = socket;
      if (
        active &&
        active.readyState === WebSocket.OPEN &&
        sessionReady
      ) {
        const probeId = ++pongProbeGeneration;
        const pongOk = await verifyPong(active, probeId);
        if (
          stopped ||
          unauthorized ||
          probeSignal.aborted ||
          probeId !== pongProbeGeneration ||
          socket !== active
        ) {
          return;
        }
        if (pongOk) {
          reconnectAttempt = 0;
          setState("connected");
          return;
        }
      }
      reconnectAttempt = 0;
      void connect();
    } catch (error) {
      if (stopped || probeSignal.aborted) {
        return;
      }
      if (error instanceof OtpError && error.isUnauthorized()) {
        haltUnauthorized();
        return;
      }
      if (unauthorized) {
        return;
      }
      scheduleReconnect();
    } finally {
      recoverScheduled = false;
    }
  };

  const scheduleRecoverProbe = () => {
    if (stopped || recoverScheduled || unauthorized) {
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

  void connect();

  return () => {
    stopped = true;
    connectGeneration += 1;
    connectAbort?.abort();
    connectAbort = null;
    recoverAbort?.abort();
    recoverAbort = null;
    invalidatePongProbes();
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
}
