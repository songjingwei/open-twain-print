import { describe, expect, it, vi } from "vitest";
import { ScanPageDownloadGate } from "./scanPageDownloads";

describe("ScanPageDownloadGate", () => {
  it("fetches each page at most once when ensureMany runs concurrently", async () => {
    const seen = new Set<string>();
    const previews = new Map<string, Blob>();
    let resolveFirst!: () => void;
    const firstGate = new Promise<void>((r) => {
      resolveFirst = r;
    });

    const fetchBlob = vi.fn(async (jobId: string, pageId: string) => {
      const t = `${jobId}:${pageId}`;
      seen.add(t);
      if (pageId === "p1") await firstGate;
      return new Blob([pageId], { type: "image/jpeg" });
    });

    const gate = new ScanPageDownloadGate(
      fetchBlob,
      (id) => previews.has(id),
      (id, blob) => {
        previews.set(id, blob);
      },
    );

    const page = { pageId: "p1", sequence: 1 };
    const a = gate.ensure("job", page);
    const b = gate.ensure("job", page);
    const c = gate.ensureMany("job", [page, page]);

    resolveFirst();
    await Promise.all([a, b, c]);

    expect(fetchBlob).toHaveBeenCalledTimes(1);
    expect(previews.has("p1")).toBe(true);
  });

  it("downloads exactly N distinct pages for N missing entries", async () => {
    const fetchBlob = vi.fn(async (_j: string, pageId: string) => {
      return new Blob([pageId]);
    });
    const previews = new Map<string, Blob>();
    const gate = new ScanPageDownloadGate(
      fetchBlob,
      (id) => previews.has(id),
      (id, blob) => previews.set(id, blob),
    );
    const pages = Array.from({ length: 50 }, (_, i) => ({
      pageId: `p${i + 1}`,
      sequence: i + 1,
    }));
    await gate.ensureMany("job-50", pages);
    expect(fetchBlob).toHaveBeenCalledTimes(50);
  });

  it("uses allSettled so other pages still download if one fails", async () => {
    const previews = new Map<string, Blob>();
    const fetchBlob = vi.fn(async (_j: string, pageId: string) => {
      if (pageId === "bad") throw new Error("fail");
      return new Blob([pageId]);
    });
    const gate = new ScanPageDownloadGate(
      fetchBlob,
      (id) => previews.has(id),
      (id, blob) => previews.set(id, blob),
    );
    await expect(
      gate.ensureMany("job", [
        { pageId: "ok", sequence: 1 },
        { pageId: "bad", sequence: 2 },
      ]),
    ).rejects.toThrow("fail");
    expect(previews.has("ok")).toBe(true);
    expect(fetchBlob).toHaveBeenCalledTimes(2);
  });

  it("does not commit preview after clear when fetch resolves late", async () => {
    let resolveFetch!: (b: Blob) => void;
    const fetchBlob = vi.fn(
      () =>
        new Promise<Blob>((r) => {
          resolveFetch = r;
        }),
    );
    const previews = new Map<string, Blob>();
    const gate = new ScanPageDownloadGate(
      fetchBlob,
      (id) => previews.has(id),
      (id, blob) => previews.set(id, blob),
    );
    const page = { pageId: "late", sequence: 1 };
    const pending = gate.ensure("job-a", page);
    gate.clear();
    resolveFetch(new Blob(["late"]));
    await pending.catch(() => {});
    expect(previews.has("late")).toBe(false);
  });

  it("does not commit when canCommit becomes false before resolve", async () => {
    let resolveFetch!: (b: Blob) => void;
    const fetchBlob = vi.fn(
      () =>
        new Promise<Blob>((r) => {
          resolveFetch = r;
        }),
    );
    const previews = new Map<string, Blob>();
    let allow = true;
    const gate = new ScanPageDownloadGate(
      fetchBlob,
      (id) => previews.has(id),
      (id, blob) => previews.set(id, blob),
    );
    const page = { pageId: "x", sequence: 1 };
    const pending = gate.ensure("job", page, () => allow);
    allow = false;
    resolveFetch(new Blob(["x"]));
    await pending;
    expect(previews.has("x")).toBe(false);
  });
});
