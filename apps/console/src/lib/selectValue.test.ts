import { describe, expect, it } from "vitest";
import { pickOption } from "./selectValue";

describe("pickOption", () => {
  it("keeps current when still valid", () => {
    expect(pickOption(300, [150, 300], 150)).toBe(300);
  });

  it("falls back to preferred when current missing", () => {
    expect(pickOption(300, [150, 200], 200)).toBe(200);
  });
});
