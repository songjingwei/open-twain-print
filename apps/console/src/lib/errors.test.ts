import { describe, expect, it } from "vitest";
import { OtpError } from "@open-twain-print/sdk";
import { formatUserError } from "./errors";

describe("formatUserError", () => {
  it("localizes device.busy submit errors", () => {
    const err = new OtpError(409, "device.busy", "device.busy");
    expect(formatUserError(err)).toBe("设备忙，请稍后再试");
  });
});

