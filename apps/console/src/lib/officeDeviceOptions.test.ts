import { describe, expect, it } from "vitest";
import type { Device } from "@open-twain-print/sdk";
import {
  groupOfficeScanDevices,
  officeDeviceOptionLabel,
  officeScanHasAlternateChannels,
  preferNetworkScanner,
  scannerBaseName,
} from "./officeDeviceOptions";

const twain: Device = {
  deviceId: "twain-1",
  name: "Canon iR-ADV C3530 III",
  status: "online",
  protocol: "twain",
  mock: false,
  canScan: true,
  canPrint: false,
};

const escl: Device = {
  deviceId: "escl-1",
  name: "Canon iR-ADV C3530 III (192.168.2.137)",
  status: "online",
  protocol: "escl",
  connectionType: "network",
  mock: false,
  canScan: true,
  canPrint: false,
};

describe("scannerBaseName", () => {
  it("strips trailing ipv4", () => {
    expect(scannerBaseName(escl.name)).toBe("Canon iR-ADV C3530 III");
    expect(scannerBaseName(twain.name)).toBe("Canon iR-ADV C3530 III");
  });
});

describe("officeDeviceOptionLabel", () => {
  it("labels network and local driver scan entries distinctly", () => {
    expect(officeDeviceOptionLabel(escl, "scan")).toBe("Canon iR-ADV C3530 III · 192.168.2.137 · 网络扫描");
    expect(officeDeviceOptionLabel(twain, "scan")).toBe("Canon iR-ADV C3530 III · 本机驱动 · 非实时");
    expect(officeDeviceOptionLabel(escl, "print")).toBe(escl.name);
  });
});

describe("groupOfficeScanDevices", () => {
  it("groups the same model and splits escl from local drivers", () => {
    const groups = groupOfficeScanDevices([twain, escl]);
    expect(groups).toHaveLength(1);
    expect(groups[0]!.title).toBe("Canon iR-ADV C3530 III");
    expect(groups[0]!.primary.map((d) => d.deviceId)).toEqual(["escl-1"]);
    expect(groups[0]!.alternate.map((d) => d.deviceId)).toEqual(["twain-1"]);
    expect(preferNetworkScanner([twain, escl])?.deviceId).toBe("escl-1");
    expect(officeScanHasAlternateChannels([twain, escl])).toBe(true);
  });
});
