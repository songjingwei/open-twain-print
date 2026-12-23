import { describe, expect, it } from "vitest";
import { mergeScanPages } from "./pagesMerge";

describe("mergeScanPages", () => {
  it("dedupes by pageId and keeps higher sequence", () => {
    const merged = mergeScanPages(
      [{ pageId: "p1", sequence: 1 }],
      [
        { pageId: "p1", sequence: 1 },
        { pageId: "p2", sequence: 2 },
      ],
    );
    expect(merged).toEqual([
      { pageId: "p1", sequence: 1 },
      { pageId: "p2", sequence: 2 },
    ]);
  });

  it("does not regress when stale snapshot has lower sequence", () => {
    const merged = mergeScanPages(
      [{ pageId: "p1", sequence: 5 }],
      [{ pageId: "p1", sequence: 3 }],
    );
    expect(merged).toEqual([{ pageId: "p1", sequence: 5 }]);
  });

  it("sorts by sequence", () => {
    const merged = mergeScanPages(
      [{ pageId: "b", sequence: 2 }],
      [{ pageId: "a", sequence: 1 }],
    );
    expect(merged.map((p) => p.pageId)).toEqual(["a", "b"]);
  });
});
