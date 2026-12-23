import type { Page } from "@open-twain-print/sdk";

export type DownloadCommitCheck = () => boolean;

/** One network fetch per jobId+pageId even under concurrent page syncs. */
export class ScanPageDownloadGate {
  private inflight = new Map<string, Promise<void>>();
  private generation = 0;

  constructor(
    private fetchBlob: (jobId: string, pageId: string) => Promise<Blob>,
    private hasPreview: (pageId: string) => boolean,
    private setPreview: (pageId: string, blob: Blob) => void,
  ) {}

  /** Drop in-flight registry; late resolves must not commit previews. */
  clear(): void {
    this.generation += 1;
    this.inflight.clear();
  }

  token(jobId: string, pageId: string): string {
    return `${jobId}:${pageId}`;
  }

  async ensure(
    jobId: string,
    page: Page,
    canCommit: DownloadCommitCheck = () => true,
  ): Promise<void> {
    if (this.hasPreview(page.pageId)) return;
    const key = this.token(jobId, page.pageId);
    const pending = this.inflight.get(key);
    if (pending) return pending;
    const genAtStart = this.generation;
    const work = (async () => {
      if (this.hasPreview(page.pageId)) return;
      const blob = await this.fetchBlob(jobId, page.pageId);
      if (this.generation !== genAtStart) return;
      if (!canCommit()) return;
      if (!this.hasPreview(page.pageId)) {
        this.setPreview(page.pageId, blob);
      }
    })();
    const tracked = work.finally(() => {
      if (this.inflight.get(key) === tracked) {
        this.inflight.delete(key);
      }
    });
    this.inflight.set(key, tracked);
    return tracked;
  }

  async ensureMany(
    jobId: string,
    pages: Page[],
    canCommit: DownloadCommitCheck = () => true,
  ): Promise<void> {
    const seen = new Set<string>();
    const unique: Page[] = [];
    for (const p of pages) {
      if (seen.has(p.pageId)) continue;
      seen.add(p.pageId);
      unique.push(p);
    }
    const results = await Promise.allSettled(
      unique.map((p) => this.ensure(jobId, p, canCommit)),
    );
    const failed = results.find((r) => r.status === "rejected");
    if (failed && failed.status === "rejected") {
      throw failed.reason;
    }
  }
}
