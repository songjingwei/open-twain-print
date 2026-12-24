import { describe, expect, it } from "vitest";
import { OtpError } from "@open-twain-print/sdk";
import { apiErrorMessage, formatUserError } from "./errors";
import { jobStatusDetail } from "./mockScenarios";

describe("formatUserError", () => {
  it("localizes device.busy submit errors", () => {
    const err = new OtpError(409, "device.busy", "device.busy");
    expect(formatUserError(err)).toBe("设备忙，请稍后再试");
  });

  it("uses the same known error codes for scan submission and job history", () => {
    const err = new OtpError(400, "device.capabilityMismatch", "Unsupported source");
    const label = "当前设备不支持所选参数，请刷新设备并检查设置";
    expect(formatUserError(err)).toBe(label);
    expect(apiErrorMessage({ error: { code: err.code, message: err.message } }, "失败")).toBe(label);
    expect(jobStatusDetail({ kind: "scan", status: "failed", errorCode: err.code })).toBe(label);
    const scanFailed = "扫描失败，请检查设备后重试";
    expect(formatUserError(new OtpError(500, "scan.failed", "The scanner returned no image."))).toBe(scanFailed);
    expect(jobStatusDetail({ kind: "scan", status: "failed", errorCode: "scan.failed" })).toBe(scanFailed);
    expect(jobStatusDetail({ kind: "scan", status: "failed" })).toBe(scanFailed);
  });
});

