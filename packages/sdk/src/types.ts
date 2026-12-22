export type Kind = "scan" | "print";

export type JobStatus =
  | "accepted"
  | "running"
  | "completed"
  | "cancelled"
  | "failed"
  | "unknown";

export interface Job {
  jobId: string;
  kind: Kind;
  deviceId: string;
  status: JobStatus;
  revision: number;
  pageCount: number;
  createdAt: string;
}

export interface Page {
  pageId: string;
  sequence: number;
}

export type JobEventType =
  | "scan.pageCompleted"
  | "scan.jobStatusChanged"
  | "print.jobStatusChanged";

export interface JobEvent {
  type: JobEventType;
  jobId: string;
  revision: number;
  pageId?: string;
  sequence?: number;
  occurredAt?: string;
}

export interface Device {
  deviceId: string;
  name: string;
  status: string;
  mock?: boolean;
}

export interface ScanPageSize {
  name: string;
}

export interface ScanOptions {
  dpi?: number;
  colorMode?: "grayscale" | "color";
  paperSource?: string;
  pageSize?: ScanPageSize | string;
  format?: string;
  jpegQuality?: number;
  /** Mock-only: number of pages to simulate (1–50, default 3). */
  mockPages?: number;
}

export interface PrintMediaSize {
  widthMm: number;
  heightMm: number;
}

export interface PrintOffsetMm {
  x: number;
  y: number;
}

export interface PrintOptions {
  paperTray?: string;
  mediaSize?: PrintMediaSize;
  scaling?: "none" | string;
  offsetMm?: PrintOffsetMm;
  copies?: number;
  duplex?: boolean;
  color?: boolean;
}

export interface HealthResponse {
  status: string;
  mode?: string;
}

export interface Capabilities {
  dpi: number[];
  colorModes: string[];
  paperSources: string[];
  pageSizes: string[];
  formats: string[];
  paperTrays?: string[];
  maxPages?: number;
}

export type WatchState = "connecting" | "connected" | "degraded";

export interface ApiErrorBody {
  error: {
    code: string;
    message: string;
  };
}

export interface ClientOptions {
  /** Origin or absolute base URL; default same-origin (`''`). */
  baseUrl?: string;
  /** Send `X-OTP-Console: 1` on protected HTTP calls (not health/version). Default: true. */
  console?: boolean;
  fetch?: typeof fetch;
  WebSocket?: typeof WebSocket;
}

export interface WatchHandle {
  /** Stop heartbeats, close the socket, and cancel pending reconnects. */
  (): void;
}
