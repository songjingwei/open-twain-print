export type Kind = "scan" | "print";

export type JobStatus =
  | "accepted"
  | "running"
  | "paused"
  | "completed"
  | "cancelled"
  | "failed"
  | "unknown";

export type JobProgressStage =
  | "scanning"
  | "rendering"
  | "spooling"
  | "submitting"
  | "submitted"
  | (string & {});

export interface JobProgress {
  stage: JobProgressStage;
  current: number;
  /** Unknown totals are JSON `null` (or omitted by old Agents); do not treat as 0 or invent a percent. */
  total?: number | null;
}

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
  progress?: JobProgress | null;
}

export interface Page {
  pageId: string;
  sequence: number;
}

export type JobEventType =
  | "scan.pageCompleted"
  | "scan.jobStatusChanged"
  | "print.jobStatusChanged"
  | "scan.jobDeleted"
  | "print.jobDeleted";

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

export interface DeviceTrayTelemetry {
  id: string;
  name: string;
  hasPaper: boolean | null;
  level?: number | null;
  capacity?: number | null;
}

export interface DeviceSupplyTelemetry {
  name: string;
  percent: number | null;
}

export interface DeviceTelemetry {
  observedAt: string;
  source: string;
  live: boolean;
  reasons: string[];
  queueDepth?: number | null;
  localQueueDepth?: number | null;
  feederHasPaper?: boolean | null;
  /** IPP printer-is-accepting-jobs; null when the Agent did not observe it. */
  acceptingJobs?: boolean | null;
  trays: DeviceTrayTelemetry[];
  supplies: DeviceSupplyTelemetry[];
}

export interface Device {
  deviceId: string;
  /** Matching eSCL or IPP endpoint when only one of each shares the address. */
  relatedDeviceId?: string;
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
  telemetry?: DeviceTelemetry | null;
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
  /** Original observations when a queue has multiple size sources. */
  sources?: PaperSizeCapabilities[];
}

export interface ScanPageSize {
  name: string;
}

/** Pass the target deviceId and settings declared in its capabilities. */
export interface ScanOptions {
  /** Target device; defaults to `mock-01` when omitted. */
  deviceId?: string;
  dpi?: number;
  colorMode?: ScanColorMode;
  /** Use a paper source declared by the selected device. */
  paperSource?: ScanPaperSource | (string & {});
  /** A preset by name, or custom dimensions in millimetres without a preset name. */
  pageSize?: ScanPageSize | string | (PrintMediaSize & { name?: never });
  format?: string;
  jpegQuality?: number;
  /** Maximum saved images, after filtering. Feeders may advance further. */
  pageLimit?: number;
  brightness?: number;
  contrast?: number;
  autoDeskew?: boolean;
  autoCrop?: boolean;
  skipBlankPages?: boolean;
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
  /** Target device; defaults to `mock-01` when omitted. */
  deviceId?: string;
  paperTray?: string;
  mediaSize?: PrintMediaSize;
  scaling?: "none" | "fit" | (string & {});
  offsetMm?: PrintOffsetMm;
  copies?: number;
  duplex?: boolean;
  duplexEdge?: "longEdge" | "shortEdge";
  color?: boolean;
}

export interface HealthResponse {
  status: string;
  mode?: string;
}

export interface VersionResponse {
  version: string;
  platform?: string;
  flavor?: string;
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
  duplexEdges?: ("longEdge" | "shortEdge")[] | null;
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
  printPaperSizes?: PaperSizeCapabilities;
  jpegQualityRange?: CapabilityRange;
  scanControls?: {
    pageLimit: CapabilityRange;
    brightness?: CapabilityRange | null;
    contrast?: CapabilityRange | null;
    autoDeskew: boolean;
    autoCrop: boolean;
    skipBlankPages: boolean;
  };
  paperTrays?: string[];
  printOptions?: PrintCapabilities;
  maxPages?: number;
  /** When present, DPI and color modes are declared per paper source. */
  scanSources?: ScanSourceCapabilities[];
}

export type PrintTrackingSource = "windows" | "ipp" | "cups" | "mock" | "none" | (string & {});

export type PrintTrackingState =
  | "pending"
  | "processing"
  | "stopped"
  | "completed"
  | "cancelled"
  | "aborted"
  | "unknown"
  | "unavailable";

/** Device-level paper output for one print job. Totals stay JSON `null` when unknown. */
export interface PrintTracking {
  jobId: string;
  source: PrintTrackingSource;
  externalJobId: string | null;
  state: PrintTrackingState;
  reasons: string[];
  impressionsCompleted: number | null;
  impressionsTotal: number | null;
  sheetsCompleted: number | null;
  sheetsTotal: number | null;
  observedAt: string;
  live: boolean;
}

export type WatchState = "connecting" | "connected" | "degraded" | "disconnected";

export interface ApiErrorBody {
  error: {
    code: string;
    message: string;
  };
}

export interface ClientOptions {
  /** Agent origin (e.g. "http://127.0.0.1:19876"). Defaults to current origin. */
  baseUrl?: string;
  fetch?: typeof fetch;
  WebSocket?: typeof WebSocket;
}

export interface WatchHandle {
  /** Stop heartbeats, close the socket, and cancel pending reconnects. */
  (): void;
}
