import { describe, expect, it } from "vitest";
import {
  isNewerPrintTracking,
  printJobStatusLabel,
  printTrackingDetails,
  printTrackingStateLabel,
  printTrackingSummary,
  shouldStopPrintTrackingPoll,
} from "./printTracking";
import type { PrintTracking } from "@open-twain-print/sdk";

const base: PrintTracking = {
  jobId: "p1",
  source: "windows",
  externalJobId: "42",
  state: "processing",
  reasons: ["media-jam"],
  impressionsCompleted: 1,
  impressionsTotal: null,
  sheetsCompleted: 1,
  sheetsTotal: null,
  observedAt: "2026-01-01T00:00:01.000Z",
  live: true,
};

describe("print tracking copy", () => {
  it("does not call Windows processing completed paper output", () => {
    expect(printTrackingStateLabel("unavailable")).toBe("无法查询设备作业");
    expect(printTrackingStateLabel("unavailable")).not.toBe("尚未绑定设备作业");
    expect(printTrackingStateLabel("processing", "windows")).toBe("作业处理中");
    expect(printTrackingStateLabel("completed", "windows")).toBe("队列报告完成");
    expect(printTrackingStateLabel("completed", "ipp")).toBe("设备报告完成");
    const details = printTrackingDetails(base);
    expect(details.join("\n")).toContain("已处理 1 面（总数未知）");
    expect(details.join("\n")).toContain("已处理 1 张（总数未知）");
    expect(details.join("\n")).toContain("请核对纸张，勿自动重印");
    expect(details.join("\n")).not.toMatch(/作业来源|跟踪状态/);
    expect(details.join("\n")).not.toMatch(/正在出纸|出纸完成|已出 /);
    expect(printTrackingSummary(base)).toContain("作业处理中");
    expect(printJobStatusLabel("completed", base)).toBe("已提交");
    expect(printJobStatusLabel("completed", null)).toBe("已完成");
  });

  it("keeps polling while unavailable on an active agent job", () => {
    const unavailable = { ...base, state: "unavailable" as const, live: false, externalJobId: null };
    expect(shouldStopPrintTrackingPoll(unavailable, { status: "accepted" })).toBe(false);
    expect(shouldStopPrintTrackingPoll(unavailable, { status: "running" })).toBe(false);
    expect(shouldStopPrintTrackingPoll(unavailable, { status: "paused" })).toBe(false);
    expect(shouldStopPrintTrackingPoll(unavailable, { status: "completed" })).toBe(true);
    expect(shouldStopPrintTrackingPoll(unavailable, { status: "running" }, { unsupported: true })).toBe(true);
    expect(shouldStopPrintTrackingPoll({ ...base, state: "completed" }, { status: "completed" })).toBe(true);
    expect(shouldStopPrintTrackingPoll({ ...base, state: "unknown" }, { status: "running" }, { softFailures: 4 })).toBe(false);
    expect(shouldStopPrintTrackingPoll({ ...base, state: "unknown" }, { status: "accepted" }, { softFailures: 4 })).toBe(false);
    expect(shouldStopPrintTrackingPoll({ ...base, state: "unknown" }, { status: "completed" }, { softFailures: 4 })).toBe(true);
    expect(shouldStopPrintTrackingPoll(base, { status: "running" }, { collapsed: true })).toBe(true);
  });

  it("drops late snapshots", () => {
    const older = { ...base, observedAt: "2026-01-01T00:00:00.000Z", impressionsCompleted: 0 };
    expect(isNewerPrintTracking(base, older)).toBe(true);
    expect(isNewerPrintTracking(older, base)).toBe(false);
  });
});
