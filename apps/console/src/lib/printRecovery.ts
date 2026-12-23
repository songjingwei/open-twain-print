import type { Job, PrintOptions } from "@open-twain-print/sdk";

export type PrintRecovery = {
  mode: "idle" | "pending";
  key: string | null;
  pdf: Blob | null;
  pdfName: string | null;
  options: PrintOptions | null;
  jobId: string | null;
  unknownJob: boolean;
  message: string | null;
};

export const MSG_UNCERTAIN =
  "上次打印结果不确定，请先核对原任务，或使用「重试原请求」；不要再次提交新的打印。";
export const MSG_LOOKUP_404 =
  "未在系统中查到对应任务，不代表一定没有出纸；请稍后再查或人工核对，勿重复提交新打印。";
export const MSG_UNKNOWN =
  "任务状态未知，无法判断是否已出纸；请核对原任务后点击「已核对，解除待办」，不要再次提交打印。";

export function idlePrintRecovery(): PrintRecovery {
  return {
    mode: "idle",
    key: null,
    pdf: null,
    pdfName: null,
    options: null,
    jobId: null,
    unknownJob: false,
    message: null,
  };
}

function clearUploadPayload(r: PrintRecovery): PrintRecovery {
  return { ...r, pdf: null, pdfName: null, options: null };
}

/** 保留 session 键：受理不确定，或已关联非终态任务（便于日后变 unknown 时核对）。 */
export function needsPendingPersistence(r: PrintRecovery): boolean {
  if (!r.key) return false;
  if (r.mode === "pending") return true;
  if (r.jobId && !r.unknownJob) return true;
  return false;
}

export function blocksFreshPrintKey(r: PrintRecovery): boolean {
  return r.mode === "pending";
}

export function printBlockedHint(r: PrintRecovery): string | null {
  if (r.mode !== "pending") return null;
  if (r.unknownJob) return MSG_UNKNOWN;
  return r.message ?? MSG_UNCERTAIN;
}

export function startPrintAttempt(
  _r: PrintRecovery,
  input: {
    key: string;
    pdf: Blob;
    pdfName: string;
    options: PrintOptions;
  },
): PrintRecovery {
  return {
    mode: "pending",
    key: input.key,
    pdf: input.pdf,
    pdfName: input.pdfName,
    options: input.options,
    jobId: null,
    unknownJob: false,
    message: null,
  };
}

export function afterPrintHttpError(r: PrintRecovery): PrintRecovery {
  if (!r.key || r.unknownJob) return r;
  return {
    ...r,
    mode: "pending",
    jobId: null,
    unknownJob: false,
    message: MSG_UNCERTAIN,
  };
}

export function afterLookupNotFound(r: PrintRecovery): PrintRecovery {
  if (!r.key || r.unknownJob) return r;
  return {
    ...r,
    mode: "pending",
    jobId: null,
    unknownJob: false,
    message: MSG_LOOKUP_404,
  };
}

function isPrintTerminal(status: Job["status"]): boolean {
  return (
    status === "completed" ||
    status === "failed" ||
    status === "cancelled"
  );
}

export function applyLinkedPrintJob(
  r: PrintRecovery,
  job: Job,
): { recovery: PrintRecovery; clearPendingKey: boolean } {
  if (job.status === "unknown") {
    return {
      recovery: clearUploadPayload({
        ...r,
        mode: "pending",
        key: r.key,
        jobId: job.jobId,
        unknownJob: true,
        message: MSG_UNKNOWN,
      }),
      clearPendingKey: false,
    };
  }
  if (isPrintTerminal(job.status)) {
    return { recovery: idlePrintRecovery(), clearPendingKey: true };
  }
  return {
    recovery: clearUploadPayload({
      ...r,
      mode: "idle",
      key: r.key,
      jobId: job.jobId,
      unknownJob: false,
      message: null,
    }),
    clearPendingKey: false,
  };
}

export function applyTrackedJobRevision(
  r: PrintRecovery,
  job: Job,
): PrintRecovery {
  if (!r.jobId || r.jobId !== job.jobId) return r;
  if (isPrintTerminal(job.status)) {
    return idlePrintRecovery();
  }
  if (job.status !== "unknown") return r;
  if (r.unknownJob) return r;
  return clearUploadPayload({
    ...r,
    mode: "pending",
    key: r.key,
    unknownJob: true,
    message: MSG_UNKNOWN,
  });
}

export function clearPendingOnTerminalTrack(
  r: PrintRecovery,
  job: Job,
): PrintRecovery | null {
  if (!r.jobId || r.jobId !== job.jobId) return null;
  if (!isPrintTerminal(job.status)) return null;
  return idlePrintRecovery();
}

export function restoreFromStoredKey(key: string): PrintRecovery {
  return {
    mode: "pending",
    key,
    pdf: null,
    pdfName: null,
    options: null,
    jobId: null,
    unknownJob: false,
    message: MSG_UNCERTAIN,
  };
}
