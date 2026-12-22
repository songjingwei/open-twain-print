const PROTO_LABELS: Record<string, string> = {
  grayscale: "灰度",
  color: "彩色",
  feeder: "自动进纸器",
  byPassTray: "手送纸盒",
  online: "在线",
  jpeg: "JPEG",
  mock: "模拟",
};

export function protocolLabel(value: string): string {
  return PROTO_LABELS[value] ?? value;
}

/** Shrink long job/device ids for list rows; full value in title. */
export function shortId(id: string, head = 10, tail = 6): string {
  if (id.length <= head + tail + 1) return id;
  return `${id.slice(0, head)}…${id.slice(-tail)}`;
}

export function capabilitiesSignature(caps: {
  dpi: number[];
  colorModes: string[];
  paperSources: string[];
  pageSizes: string[];
  formats: string[];
  paperTrays: string[];
  maxPages: number;
  mockScanScenarios?: string[];
  mockPrintScenarios?: string[];
}): string {
  return JSON.stringify(caps);
}
