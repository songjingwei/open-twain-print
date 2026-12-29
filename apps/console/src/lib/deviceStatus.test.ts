import { describe, expect, it } from "vitest";
import type { Device } from "@open-twain-print/sdk";
import {
  deviceStatusDetails,
  deviceStatusSummary,
  feederLine,
  isBlockingReason,
  jobProgressLine,
  reasonLabel,
  supplyLine,
  trayLine,
  trayRemain,
} from "./deviceStatus";

const canon: Device = {
  deviceId: "canon",
  name: "Canon",
  status: "idle",
  canScan: false,
  canPrint: true,
  telemetry: {
    observedAt: "2026-01-01T00:00:00.000Z",
    source: "windows-spooler+ipp",
    live: true,
    acceptingJobs: true,
    reasons: ["media-empty-report"],
    feederHasPaper: null,
    queueDepth: 2,
    localQueueDepth: 0,
    trays: [
      { id: "ipp:tray-1", name: "Tray 1", hasPaper: false, level: 0, capacity: 250 },
      { id: "ipp:tray-2", name: "Tray 2", hasPaper: false },
      { id: "ipp:tray-3", name: "Tray 3", hasPaper: false },
      { id: "ipp:tray-4", name: "Tray 4", hasPaper: false },
      { id: "byPassTray", name: "Stack Bypass", hasPaper: true, level: 200, capacity: 100 },
    ],
    supplies: [
      { name: "Canon GPR-53 Black Toner", percent: 80 },
      { name: "Cyan", percent: 12 },
      { name: "Magenta", percent: null },
      { name: "Yellow", percent: 140 },
    ],
  },
};

describe("reason labels", () => {
  it("keeps report/warning suffixes and does not treat media-empty-report as blocking", () => {
    expect(reasonLabel("media-empty-report")).toBe("缺纸（报告）");
    expect(reasonLabel("media-jam-warning")).toBe("卡纸（警告）");
    expect(reasonLabel("media-jam-error")).toBe("卡纸（错误）");
    expect(reasonLabel("scanner-adf-empty")).toBe("ADF 无纸");
    expect(isBlockingReason("media-empty-report")).toBe(false);
    expect(isBlockingReason("media-jam")).toBe(true);
  });
});

describe("device status copy", () => {
  it("summarizes idle+acceptingJobs with empty trays without ADF unknown on a printer", () => {
    const summary = deviceStatusSummary(canon, "print");
    expect(summary).toContain("空闲");
    expect(summary).not.toContain("idle");
    expect(summary).toContain("4 个纸盒无纸");
    expect(summary).not.toContain("缺纸");
    expect(summary).toContain("排队 2");
    expect(summary).not.toContain("ADF");
    expect(summary).not.toContain("暂不接件");
    expect(feederLine(canon, "print")).toBeNull();

    const details = deviceStatusDetails(canon, "print");
    expect(details.some((line) => line.startsWith("提示：") && line.includes("缺纸（报告）"))).toBe(true);
    expect(details.some((line) => line.startsWith("异常："))).toBe(false);
    expect(details.filter((line) => line.includes("ADF")).length).toBe(0);
    expect(details).toContain("纸盒 1：无纸，余 0/250");
    expect(details).toContain("手动送纸：有纸");
    expect(details).toContain("黑色碳粉（Canon GPR-53 Black Toner）：80%");
    expect(details).toContain("青色碳粉（Cyan）：12%");
    expect(details).toContain("品红色碳粉（Magenta）：未知");
    expect(details).toContain("黄色碳粉（Yellow）：未知");
    expect(details).toContain("实时 · Windows 打印队列 与 IPP 设备");
    expect(details).toContain("正在接受作业");
    expect(details).toContain("本机排队 0 项");
    expect(details).toContain("设备排队 2 项");
  });

  it.each(["media-empty", "media-empty-report"])("retains %s when no tray reports being empty", (reason) => {
    const printer = { ...canon, telemetry: { ...canon.telemetry!, trays: [], reasons: [reason] } };
    expect(deviceStatusSummary(printer, "print")).toContain("缺纸");
  });

  it("does not treat cached online as live", () => {
    const cached: Device = {
      deviceId: "q",
      name: "Queue",
      status: "online",
      canPrint: true,
      canScan: false,
      telemetry: {
        observedAt: "2026-01-01T00:00:00.000Z",
        source: "windows-spooler",
        live: false,
        reasons: [],
        trays: [],
        supplies: [],
      },
    };
    expect(deviceStatusSummary(cached, "print")).toBe("非实时 · 在线");
    expect(deviceStatusSummary(cached, "print")).not.toContain("online");
    expect(deviceStatusDetails(cached, "print")[0]).toMatch(/^缓存/);
  });

  it("shows ADF unknown only for scanners", () => {
    const scanner: Device = {
      ...canon,
      canScan: true,
      canPrint: true,
      telemetry: { ...canon.telemetry!, feederHasPaper: null },
    };
    expect(feederLine(scanner, "scan")).toBe("ADF 纸张未知");
    expect(feederLine(scanner, "print")).toBeNull();
    expect(feederLine({ ...scanner, canScan: false }, "scan")).toBeNull();
  });

  it("falls back to list status when telemetry is missing", () => {
    expect(deviceStatusSummary({ deviceId: "x", name: "x", status: "offline" })).toBe("离线");
    expect(deviceStatusDetails({ deviceId: "x", name: "x", status: "offline" })).toEqual([]);
  });

  it("ignores invalid tray remain and supply percent", () => {
    expect(trayRemain({ level: 200, capacity: 100 })).toBeNull();
    expect(trayRemain({ level: -1, capacity: 250 })).toBeNull();
    expect(trayLine({ id: "tray-1", name: "Tray 1", hasPaper: null })).toBe("纸盒 1：未知");
    expect(supplyLine({ name: "Black", percent: 101 })).toBe("黑色碳粉（Black）：未知");
    expect(supplyLine({ name: "Black", percent: 80 })).toBe("黑色碳粉（Black）：80%");
  });

  it.each([
    ["adf-loaded", true, "ADF 有纸"],
    ["scanner-adf-empty", false, "ADF 无纸"],
  ] as const)("shows %s once in the summary and details", (reason, hasPaper, label) => {
    const scanner: Device = {
      deviceId: "s", name: "Scanner", status: "loaded", canScan: true, canPrint: false,
      telemetry: {
        observedAt: "2026-01-01T00:00:00.000Z", source: "escl", live: true,
        reasons: [reason], feederHasPaper: hasPaper, trays: [], supplies: [],
      },
    };
    expect(deviceStatusSummary(scanner, "scan")).toBe(`就绪 · ${label}`);
    expect(deviceStatusSummary(scanner, "scan")).not.toContain("loaded");
    const details = deviceStatusDetails(scanner, "scan");
    expect(details.filter((line) => line.includes("ADF")).length).toBe(1);
    expect(details.some((line) => line.startsWith("异常："))).toBe(false);
  });
});

describe("job progress", () => {
  it("does not invent a percent when total is null", () => {
    expect(jobProgressLine({
      kind: "print", status: "running", pageCount: 0,
      progress: { stage: "submitting", current: 0, total: null },
    })).toBe("正在提交（页数未知）");
    expect(jobProgressLine({
      kind: "print", status: "running", pageCount: 0,
      progress: { stage: "submitted", current: 3, total: null },
    })).toBe("已提交到系统或设备（不等于出纸）");
    expect(jobProgressLine({
      kind: "scan", status: "running", pageCount: 2,
      progress: { stage: "scanning", current: 2, total: null },
    })).toBe("已扫描 2 面");
    expect(jobProgressLine({
      kind: "print", status: "running", pageCount: 0,
      progress: { stage: "spooling", current: 1, total: 4 },
    })).toBe("已送队列 1/4 页");
  });
});
