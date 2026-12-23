import type { Job, Page } from "@open-twain-print/sdk";
import { isActiveStatus } from "./jobs";

export function scanNeedsPageSync(
  job: Job,
  listedPages: Page[],
  hasPreview: (pageId: string) => boolean,
): boolean {
  if (job.status === "cancelled") return false;
  const ready = listedPages.filter((p) => hasPreview(p.pageId)).length;
  if (isActiveStatus(job.status)) return true;
  if (job.pageCount > listedPages.length) return true;
  if (job.pageCount > ready) return true;
  return false;
}
