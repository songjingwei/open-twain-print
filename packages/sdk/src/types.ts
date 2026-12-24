export type Kind = "scan" | "print";

export type JobStatus =
  | "accepted"
  | "running"
  | "paused"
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
  /** Present on failed, paused, or unknown outcomes; cleared after successful resume. */
  errorCode?: string | null;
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

export type DeviceConnectionType = "usb" | "network" | "unknown" | "virtual";
export type ScannerProtocol = "twain" | "wia" | "escl";
export type ScanColorMode = "grayscale" | "color" | "blackWhite";
export type ScanPaperSource = "feeder" | "flatbed" | "duplex";

export interface Device {
  deviceId: string;
  name: string;
  status: string;
  mock?: boolean;
  /** Older Agents omit both flags and expose a multifunction device. */
  canScan?: boolean;
  canPrint?: boolean;
  connectionType?: DeviceConnectionType;
  /** Scanner protocols include twain, wia and escl. Other devices may report other protocols. */
  protocol?: string;
  manufacturer?: string;
  model?: string;
  driverName?: string;
  /** Visible in device discovery but cannot execute jobs. */
  discoveryOnly?: boolean;
}

export interface PaperSizeInfo extends PrintMediaSize {
  name: string;
}

export interface CustomPaperSizeRange {
  maxWidthMm: number;
  maxHeightMm: number;
  minWidthMm?: number;
  minHeightMm?: number;
  stepWidthMm?: number;
  stepHeightMm?: number;
}

export interface PaperSizeCapabilities {
  sizes: PaperSizeInfo[];
  customRanges: CustomPaperSizeRange[];
  source: string;
  /** Original observations when a read-only queue has multiple size sources. */
  sources?: PaperSizeCapabilities[];
}

export interface ScanPageSize {
  name: string;
}

export type MockScanScenario = "normal" | "jam" | "offline" | "busy";

export type MockPrintScenario =
  | "normal"
  | "busy"
  | "offline"
  | "outOfPaper"
  | "unknown";

/** For a real scanner, pass its deviceId and settings declared in its capabilities. */
export interface ScanOptions {
  /** Target device; default `mock-01` when omitted (legacy). */
  deviceId?: string;
  dpi?: number;
  colorMode?: ScanColorMode;
  /** Use a paper source declared by the selected device. */
  paperSource?: ScanPaperSource | (string & {});
  /** A preset by name, or custom dimensions in millimetres without a preset name. */
  pageSize?: ScanPageSize | string | (PrintMediaSize & { name?: never });
  format?: string;
  jpegQuality?: number;
  /** Mock-only: 1–50. Server default is 3 when omitted; SDK also sends 3 when deviceId is omitted. */
  mockPages?: number;
  /** Mock-only fault scenario for scan. */
  mockScenario?: MockScanScenario;
  /** Mock-only: page index (1..mockPages) where jam/offline triggers; default 1. */
  mockFaultPage?: number;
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
  /** Target device; default `mock-01` when omitted (legacy). */
  deviceId?: string;
  paperTray?: string;
  mediaSize?: PrintMediaSize;
  scaling?: "none" | "fit" | (string & {});
  offsetMm?: PrintOffsetMm;
  copies?: number;
  duplex?: boolean;
  color?: boolean;
  /** Mock-only fault scenario for print. */
  mockScenario?: MockPrintScenario;
}

export interface HealthResponse {
  status: string;
  mode?: string;
}

export interface ScanSourceCapabilities {
  paperSource: string;
  dpi: number[];
  colorModes: string[];
  pageSizes?: string[];
  paperSizes?: PaperSizeCapabilities;
}

export interface CapabilityRange {
  min: number;
  max: number;
}

export interface PrintCapabilities {
  mediaSizes: PrintMediaSize[];
  scalingModes: string[];
  copies: CapabilityRange;
  duplex: boolean[];
  color: boolean[];
  /** Inclusive limits for each axis in millimetres. */
  offsetMm: CapabilityRange;
}

export interface Capabilities {
  dpi: number[];
  colorModes: string[];
  paperSources: string[];
  pageSizes: string[];
  formats: string[];
  scanPaperSizes?: PaperSizeCapabilities;
  /** Also available for read-only queues. Does not grant permission to print. */
  printPaperSizes?: PaperSizeCapabilities;
  jpegQualityRange?: CapabilityRange;
  paperTrays?: string[];
  printOptions?: PrintCapabilities;
  maxPages?: number;
  /** When present, DPI and color modes are declared per paper source. */
  scanSources?: ScanSourceCapabilities[];
  /** Mock device: supported scan simulation scenarios. */
  mockScanScenarios?: string[];
  /** Mock device: supported print simulation scenarios. */
  mockPrintScenarios?: string[];
}

export type WatchState = "connecting" | "connected" | "degraded" | "unauthorized" | "disconnected";

export interface OriginGrant {
  origin: string;
  scan: boolean;
  print: boolean;
}

export interface PairingCode {
  code: string;
  expiresAt: string;
}

export interface Session extends OriginGrant {
  expiresAt: string;
}

export interface ApiErrorBody {
  error: {
    code: string;
    message: string;
  };
}

export interface ClientOptions {
  /** Agent origin only. Business clients must specify a loopback origin. */
  baseUrl?: string;
  /** Defaults to same-origin console mode. Use false to pair from HTTPS. */
  console?: boolean;
  fetch?: typeof fetch;
  WebSocket?: typeof WebSocket;
}

export interface WatchHandle {
  /** Stop heartbeats, close the socket, and cancel pending reconnects. */
  (): void;
}
