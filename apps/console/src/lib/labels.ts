import type { DeviceConnectionType } from "@open-twain-print/sdk";

const CONNECTION_TYPE_LABELS: Record<DeviceConnectionType, string> = {
  usb: "USB",
  network: "网络",
  unknown: "未知",
  virtual: "虚拟",
};

export function connectionTypeLabel(value: DeviceConnectionType): string {
  return CONNECTION_TYPE_LABELS[value] ?? value;
}

const PROTO_LABELS: Record<string, string> = {
  grayscale: "灰度",
  color: "彩色",
  blackWhite: "黑白",
  feeder: "自动进纸器（ADF）",
  duplex: "双面进纸",
  flatbed: "平板",
  twain: "TWAIN",
  wia: "WIA",
  escl: "eSCL",
  ipp: "IPP",
  byPassTray: "手送纸盒",
  online: "在线",
  idle: "空闲",
  loaded: "就绪",
  processing: "处理中",
  stopped: "已停止",
  offline: "离线",
  busy: "忙碌",
  paused: "已暂停",
  error: "异常",
  unknown: "未知",
  jpeg: "JPEG",
  mock: "模拟",
  hybrid: "支持真实扫描与模拟设备",
};

export function paperTrayLabel(id: string): string {
  if (id === "default") return "自动（跟随驱动）";
  if (/^(auto|autoselect|automaticallyselect|automatic|automaticselection|自动选择|自动选纸|自动选择纸盒|自動選擇)$/i.test(id.replace(/[ _-]/g, ""))) return "自动";
  if (/^(manual( paper feed|feed)?|stack[ -]bypass)$/i.test(id)) return "手动送纸";
  if (/^bypasstray$/i.test(id)) return "手送纸盒";
  const match = /^(?:ipp:)?(?:tray|drawer)[ -]?(\d+)$/i.exec(id);
  return match ? `纸盒 ${match[1]}` : protocolLabel(id);
}

export function protocolLabel(value: string): string {
  if (Object.hasOwn(PROTO_LABELS, value)) return PROTO_LABELS[value]!;
  const key = value.toLowerCase();
  return Object.hasOwn(PROTO_LABELS, key) ? PROTO_LABELS[key]! : value;
}

/** Shrink long job/device ids for list rows; full value in title. */
export function shortId(id: string, head = 10, tail = 6): string {
  if (id.length <= head + tail + 1) return id;
  return `${id.slice(0, head)}…${id.slice(-tail)}`;
}
