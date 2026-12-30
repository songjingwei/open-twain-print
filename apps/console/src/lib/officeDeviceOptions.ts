import type { Device } from "@open-twain-print/sdk";

const SCAN_PROTOCOL_RANK: Record<string, number> = { escl: 0, twain: 1, wia: 2 };

/** Strip trailing IPv4 parenthetical from NAPS2 display names. */
export function scannerBaseName(name: string): string {
  return name.replace(/\s*\(\d{1,3}(?:\.\d{1,3}){3}\)\s*$/, "").trim();
}

export function extractIpv4FromName(name: string): string | null {
  const match = /\((\d{1,3}(?:\.\d{1,3}){3})\)\s*$/.exec(name);
  return match?.[1] ?? null;
}

function scanProtocolRank(protocol: string | undefined): number {
  if (!protocol) return 9;
  return SCAN_PROTOCOL_RANK[protocol] ?? 9;
}

export function officeDeviceOptionLabel(device: Device, mode: "scan" | "print"): string {
  if (device.mock || device.discoveryOnly || mode === "print") return device.name;
  const base = scannerBaseName(device.name);
  if (device.protocol === "escl") {
    const ip = extractIpv4FromName(device.name);
    return ip ? `${base} · ${ip} · 网络扫描` : `${base} · 网络扫描`;
  }
  if (device.protocol === "twain" || device.protocol === "wia") {
    return `${base} · 本机驱动 · 非实时`;
  }
  return device.name;
}

export type OfficeScanDeviceGroup = {
  key: string;
  title: string;
  primary: Device[];
  alternate: Device[];
};

/** Group scan-capable real devices by model; eSCL entries are primary, TWAIN/WIA are alternates. */
export function groupOfficeScanDevices(devices: Device[]): OfficeScanDeviceGroup[] {
  const scanReals = devices.filter((dev) => !dev.mock && !dev.discoveryOnly && dev.canScan !== false);
  const byKey = new Map<string, Device[]>();
  for (const dev of scanReals) {
    const key = scannerBaseName(dev.name).toLowerCase();
    const bucket = byKey.get(key) ?? [];
    bucket.push(dev);
    byKey.set(key, bucket);
  }

  const groups: OfficeScanDeviceGroup[] = [];
  for (const [key, members] of byKey) {
    const sorted = [...members].sort(
      (a, b) => scanProtocolRank(a.protocol) - scanProtocolRank(b.protocol) || a.name.localeCompare(b.name, "zh"),
    );
    const primary = sorted.filter((dev) => dev.protocol === "escl");
    const alternate = sorted.filter((dev) => dev.protocol !== "escl");
    groups.push({
      key,
      title: scannerBaseName(sorted[0]!.name),
      primary: primary.length ? primary : sorted,
      alternate: primary.length ? alternate : [],
    });
  }
  return groups.sort((a, b) => a.title.localeCompare(b.title, "zh"));
}

/** Prefer eSCL when multiple scan protocols expose the same model (SDK / auto-pick helpers). */
export function preferNetworkScanner(devices: Device[]): Device | null {
  const groups = groupOfficeScanDevices(devices);
  for (const group of groups) {
    const preferred = group.primary[0];
    if (preferred) return preferred;
  }
  return null;
}

export function officeScanHasAlternateChannels(devices: Device[]): boolean {
  return groupOfficeScanDevices(devices).some((group) => group.alternate.length > 0);
}
