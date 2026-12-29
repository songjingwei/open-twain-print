import { describe, expect, it } from "vitest";
import {
  clampMockFaultPage,
  declaredMockScenarios,
  jobStatusDetail,
  mockPrintScenarioHint,
  mockScanScenarioHint,
  shouldShowMockFaultPage,
} from "./mockScenarios";

describe("declaredMockScenarios", () => {
  it("returns null when capability list is missing or empty", () => {
    expect(declaredMockScenarios(undefined)).toBeNull();
    expect(declaredMockScenarios([])).toBeNull();
  });

  it("returns a copy when declared", () => {
    const list = ["normal", "busy"];
    expect(declaredMockScenarios(list)).toEqual(list);
  });
});

describe("mockScanScenarioHint", () => {
  it("describes busy as unconditional submit rejection", () => {
    const hint = mockScanScenarioHint("busy");
    expect(hint).toMatch(/409/);
    expect(hint).not.toMatch(/正在执行/);
  });
});

describe("mockPrintScenarioHint", () => {
  it("describes busy as unconditional submit rejection", () => {
    const hint = mockPrintScenarioHint("busy");
    expect(hint).toMatch(/409/);
    expect(hint).not.toMatch(/正在执行/);
  });
});

describe("shouldShowMockFaultPage", () => {
  it("only jam and offline need fault page", () => {
    expect(shouldShowMockFaultPage("jam")).toBe(true);
    expect(shouldShowMockFaultPage("offline")).toBe(true);
    expect(shouldShowMockFaultPage("busy")).toBe(false);
    expect(shouldShowMockFaultPage("normal")).toBe(false);
  });
});

describe("clampMockFaultPage", () => {
  it("clamps to 1..mockPages", () => {
    expect(clampMockFaultPage(0, 5)).toBe(1);
    expect(clampMockFaultPage(99, 3)).toBe(3);
  });
});

describe("jobStatusDetail", () => {
  it("always warns not to reprint for unknown print jobs", () => {
    expect(
      jobStatusDetail({
        kind: "print",
        status: "unknown",
        errorCode: "print.outcomeUnknown",
      }),
    ).toBe("打印结果未知。请勿重复提交");

    expect(
      jobStatusDetail({
        kind: "print",
        status: "unknown",
        errorCode: null,
      }),
    ).toBe("结果未知，请勿重复提交");
  });

  it("shows error label for paused print", () => {
    expect(
      jobStatusDetail({
        kind: "print",
        status: "paused",
        errorCode: "device.outOfPaper",
      }),
    ).toBe("缺纸");
  });

});

