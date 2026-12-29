import { describe, expect, it } from "vitest";
import type { Job, JobEvent } from "@open-twain-print/sdk";
import {
  formatJobStatus,
  isActiveStatus,
  isTerminalStatus,
  mergeJobList,
  reconcileJobList,
  shouldRefreshJob,
  sortJobs,
} from "./jobs";

const base = (partial: Partial<Job> & Pick<Job, "jobId">): Job => ({
  kind: "scan",
  deviceId: "mock-01",
  status: "running",
  revision: 1,
  pageCount: 0,
  createdAt: "2026-01-01T00:00:00.000Z",
  ...partial,
});

describe("mergeJobList", () => {
  it("preserves the list when polling returns the same or an older revision", () => {
    const paused = base({ jobId: "p", revision: 3, kind: "print", status: "paused" });
    const list = [paused];
    expect(mergeJobList(list, [{ ...paused }])).toBe(list);
    expect(mergeJobList(list, [{ ...paused, revision: 2, status: "running" }])).toBe(list);
  });

  it("keeps newer revision", () => {
    const a = base({ jobId: "j1", revision: 2, status: "running" });
    const b = base({ jobId: "j1", revision: 5, status: "completed" });
    const merged = mergeJobList([a], [b]);
    expect(merged).toHaveLength(1);
    expect(merged[0].revision).toBe(5);
    expect(merged[0].status).toBe("completed");
  });
});

describe("shouldRefreshJob", () => {
  it("ignores stale status events", () => {
    const jobs = [base({ jobId: "j1", revision: 10 })];
    const ev: JobEvent = {
      type: "scan.jobStatusChanged",
      jobId: "j1",
      revision: 8,
    };
    expect(shouldRefreshJob(jobs, ev)).toBeNull();
  });

  it("accepts page completed for same revision", () => {
    const jobs = [base({ jobId: "j1", revision: 3 })];
    const ev: JobEvent = {
      type: "scan.pageCompleted",
      jobId: "j1",
      revision: 3,
      pageId: "p1",
      sequence: 1,
    };
    expect(shouldRefreshJob(jobs, ev)).toEqual({ kind: "scan", jobId: "j1" });
  });
});

describe("sortJobs", () => {
  it("orders by createdAt desc", () => {
    const older = base({
      jobId: "a",
      createdAt: "2026-01-01T00:00:00.000Z",
    });
    const newer = base({
      jobId: "b",
      createdAt: "2026-01-02T00:00:00.000Z",
    });
    expect(sortJobs([older, newer]).map((j) => j.jobId)).toEqual(["b", "a"]);
  });
});

describe("reconcileJobList", () => {
  it("drops jobs missing from a full snapshot", () => {
    const kept = base({ jobId: "keep", revision: 2, status: "completed" });
    const gone = base({ jobId: "gone", revision: 1, status: "completed" });
    const snapshot = [base({ jobId: "keep", revision: 2, status: "completed" })];
    const next = reconcileJobList([kept, gone], snapshot);
    expect(next.map((j) => j.jobId)).toEqual(["keep"]);
  });
});

describe("isActiveStatus", () => {
  it("marks accepted, running and paused as active", () => {
    expect(isActiveStatus("accepted")).toBe(true);
    expect(isActiveStatus("running")).toBe(true);
    expect(isActiveStatus("paused")).toBe(true);
    expect(isActiveStatus("completed")).toBe(false);
  });
});

describe("isTerminalStatus", () => {
  it("marks completed, cancelled and failed as terminal", () => {
    expect(isTerminalStatus("completed")).toBe(true);
    expect(isTerminalStatus("cancelled")).toBe(true);
    expect(isTerminalStatus("failed")).toBe(true);
    expect(isTerminalStatus("running")).toBe(false);
  });
});

describe("formatJobStatus", () => {
  it("includes paused label", () => {
    expect(formatJobStatus("paused")).toBe("已暂停");
  });
});
