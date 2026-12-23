import { describe, expect, it } from "vitest";
import type { Job, Page } from "@open-twain-print/sdk";
import { scanNeedsPageSync } from "./scanPageSync";

const job = (partial: Partial<Job>): Job => ({
  jobId: "j1",
  kind: "scan",
  deviceId: "mock-01",
  status: "completed",
  revision: 1,
  pageCount: 50,
  createdAt: "2026-01-01T00:00:00.000Z",
  ...partial,
});

const pages50 = (): Page[] =>
  Array.from({ length: 50 }, (_, i) => ({
    pageId: `p${i + 1}`,
    sequence: i + 1,
  }));

describe("scanNeedsPageSync", () => {
  it("keeps polling when list is full but previews are not", () => {
    const listed = pages50();
    const ready = new Set(listed.slice(0, 40).map((p) => p.pageId));
    expect(
      scanNeedsPageSync(job({ status: "completed" }), listed, (id) =>
        ready.has(id),
      ),
    ).toBe(true);
  });

  it("stops when previews match pageCount", () => {
    const listed = pages50();
    expect(
      scanNeedsPageSync(job({ status: "completed" }), listed, () => true),
    ).toBe(false);
  });
});
