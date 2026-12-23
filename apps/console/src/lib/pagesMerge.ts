import type { Page } from "@open-twain-print/sdk";

/** Merge page lists by pageId; keep max sequence when duplicate ids (never regress). */
export function mergeScanPages(
  existing: Page[],
  incoming: Page[],
): Page[] {
  const map = new Map<string, Page>();
  for (const p of existing) {
    map.set(p.pageId, p);
  }
  for (const p of incoming) {
    const prev = map.get(p.pageId);
    if (!prev || p.sequence >= prev.sequence) {
      map.set(p.pageId, p);
    }
  }
  return [...map.values()].sort((a, b) => a.sequence - b.sequence);
}
