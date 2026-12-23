import { describe, expect, it } from "vitest";
import { OtpError } from "@open-twain-print/sdk";
import { shouldClearPendingOnPrintError } from "./printSubmitErrors";

describe("printSubmitErrors", () => {
  it("clears pending on device.busy even when status is 409", () => {
    expect(
      shouldClearPendingOnPrintError(
        new OtpError(409, "device.busy", "busy"),
      ),
    ).toBe(true);
  });

  it("retains pending on idempotency.conflict", () => {
    expect(
      shouldClearPendingOnPrintError(
        new OtpError(409, "idempotency.conflict", "c"),
      ),
    ).toBe(false);
  });

  it("retains pending on 5xx and network", () => {
    expect(
      shouldClearPendingOnPrintError(new OtpError(502, "x", "x")),
    ).toBe(false);
    expect(shouldClearPendingOnPrintError(new TypeError("fail"))).toBe(
      false,
    );
  });

  it("clears pending on unrelated 409", () => {
    expect(
      shouldClearPendingOnPrintError(new OtpError(409, "validation.failed", "c")),
    ).toBe(true);
  });
});
