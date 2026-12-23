import type { Job, JobEvent, Kind } from "@open-twain-print/sdk";

export type { WatchState as WsState } from "@open-twain-print/sdk";
import type { WatchState as WsState } from "@open-twain-print/sdk";

export function isActiveStatus(status: Job["status"]): boolean {
  return (
    status === "accepted" ||
    status === "running" ||
    status === "paused"
  );
}

export function sortJobs(jobs: Job[]): Job[] {
  return [...jobs].sort(
    (a, b) => new Date(b.createdAt).getTime() - new Date(a.createdAt).getTime(),
  );
}

export function mergeJobList(existing: Job[], incoming: Job[]): Job[] {
  const map = new Map(existing.map((j) => [j.jobId, j] as const));
  let changed = false;
  for (const job of incoming) {
    const prev = map.get(job.jobId);
    if (!prev || job.revision > prev.revision) {
      map.set(job.jobId, job);
      changed = true;
    }
  }
  // Keep focus and pointer targets on paused jobs during unchanged polls.
  return changed ? sortJobs([...map.values()]) : existing;
}

/** Apply WS event hint: returns job to refetch when event may be newer than local state. */
export function shouldRefreshJob(
  jobs: Job[],
  event: JobEvent,
): { kind: Kind; jobId: string } | null {
  const kind: Kind = event.type.startsWith("print") ? "print" : "scan";
  const job = jobs.find((j) => j.jobId === event.jobId);
  if (event.type === "scan.pageCompleted") {
    if (job && event.revision < job.revision) return null;
    return { kind: "scan", jobId: event.jobId };
  }
  if (
    event.type === "scan.jobStatusChanged" ||
    event.type === "print.jobStatusChanged"
  ) {
    if (job && event.revision <= job.revision) return null;
    return { kind, jobId: event.jobId };
  }
  return null;
}

export function formatJobStatus(status: Job["status"]): string {
  const map: Record<Job["status"], string> = {
    accepted: "已受理",
    running: "执行中",
    paused: "已暂停",
    completed: "已完成",
    cancelled: "已取消",
    failed: "失败",
    unknown: "未知",
  };
  return map[status] ?? status;
}

export function wsStateLabel(state: WsState): string {
  switch (state) {
    case "connected":
      return "已连接";
    case "connecting":
      return "连接中";
    case "unauthorized":
      return "授权失效，已停止重连";
    case "disconnected":
      return "连接中断，已停止重连";
    case "degraded":
      return "降级（轮询中）";
  }
}
