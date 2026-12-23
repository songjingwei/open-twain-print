import { describe, expect, it } from "vitest";
import type { Job } from "@open-twain-print/sdk";
import {
  MSG_UNKNOWN,
  afterLookupNotFound,
  afterPrintHttpError,
  applyLinkedPrintJob,
  applyTrackedJobRevision,
  blocksFreshPrintKey,
  idlePrintRecovery,
  printBlockedHint,
  startPrintAttempt,
} from "./printRecovery";

const job = (partial: Partial<Job> = {}): Job => ({
  jobId: "j1",
  kind: "print",
  deviceId: "mock-01",
  status: "accepted",
  revision: 1,
  pageCount: 1,
  createdAt: "2026-01-01T00:00:00.000Z",
  ...partial,
});

const blob = new Blob(["x"], { type: "application/pdf" });

describe("printRecovery", () => {
  it("writes pending before upload via startPrintAttempt", () => {
    const r = startPrintAttempt(idlePrintRecovery(), {
      key: "print-ab",
      pdf: blob,
      pdfName: "a.pdf",
      options: { deviceId: "mock-01" },
    });
    expect(r.mode).toBe("pending");
    expect(blocksFreshPrintKey(r)).toBe(true);
  });

  it("keeps key on http error", () => {
    const base = startPrintAttempt(idlePrintRecovery(), {
      key: "k1",
      pdf: blob,
      pdfName: "a.pdf",
      options: {},
    });
    const r = afterPrintHttpError(base);
    expect(r.key).toBe("k1");
    expect(r.pdf).toBe(blob);
  });

  it("unknown on link blocks same-key remediation", () => {
    const base = startPrintAttempt(idlePrintRecovery(), {
      key: "k2",
      pdf: blob,
      pdfName: "b.pdf",
      options: {},
    });
    const { recovery, clearPendingKey } = applyLinkedPrintJob(
      base,
      job({ status: "unknown" }),
    );
    expect(clearPendingKey).toBe(false);
    expect(recovery.unknownJob).toBe(true);
    expect(printBlockedHint(recovery)).toBe(MSG_UNKNOWN);
  });

  it("tracks job revision to unknown after accepted", () => {
    const base = startPrintAttempt(idlePrintRecovery(), {
      key: "k3",
      pdf: blob,
      pdfName: "c.pdf",
      options: {},
    });
    const { recovery: linked, clearPendingKey } = applyLinkedPrintJob(
      base,
      job({ status: "accepted", jobId: "j9" }),
    );
    expect(linked.mode).toBe("idle");
    expect(linked.jobId).toBe("j9");
    expect(linked.pdf).toBeNull();
    expect(clearPendingKey).toBe(false);
    expect(linked.key).toBe("k3");
    const r = applyTrackedJobRevision(
      linked,
      job({ jobId: "j9", status: "unknown", revision: 5 }),
    );
    expect(r.unknownJob).toBe(true);
    expect(r.mode).toBe("pending");
  });

  it("lookup 404 stays pending", () => {
    const r = afterLookupNotFound(
      startPrintAttempt(idlePrintRecovery(), {
        key: "k4",
        pdf: blob,
        pdfName: "d.pdf",
        options: {},
      }),
    );
    expect(r.message).toMatch(/不代表/);
  });

  it("completed job clears recovery", () => {
    const base = startPrintAttempt(idlePrintRecovery(), {
      key: "k5",
      pdf: blob,
      pdfName: "e.pdf",
      options: {},
    });
    const { clearPendingKey, recovery } = applyLinkedPrintJob(
      base,
      job({ status: "completed" }),
    );
    expect(clearPendingKey).toBe(true);
    expect(recovery.mode).toBe("idle");
  });
});
