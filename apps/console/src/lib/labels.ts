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
  byPassTray: "手送纸盒",
  online: "在线",
  offline: "离线",
  busy: "忙碌",
  paused: "已暂停",
  error: "异常",
  unknown: "未知",
  jpeg: "JPEG",
  mock: "模拟",
  hybrid: "支持真实扫描与模拟设备",
};

export function protocolLabel(value: string): string {
  return Object.hasOwn(PROTO_LABELS, value) ? PROTO_LABELS[value]! : value;
}

/** Shrink long job/device ids for list rows; full value in title. */
export function shortId(id: string, head = 10, tail = 6): string {
  if (id.length <= head + tail + 1) return id;
  return `${id.slice(0, head)}…${id.slice(-tail)}`;
}
