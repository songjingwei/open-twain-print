/** Single key awaiting reconciliation after refresh (no PDF). */

export const PRINT_PENDING_KEY_STORAGE = "otp.console.printPendingKey";
export const SCAN_SELECTED_JOB_STORAGE = "otp.console.scanSelectedJobId";

export function readPendingPrintKey(): string | null {
  try {
    const key = sessionStorage.getItem(PRINT_PENDING_KEY_STORAGE);
    return key && key.length > 0 ? key : null;
  } catch {
    return null;
  }
}

export function writePendingPrintKey(key: string | null): void {
  try {
    if (!key) {
      sessionStorage.removeItem(PRINT_PENDING_KEY_STORAGE);
    } else {
      sessionStorage.setItem(PRINT_PENDING_KEY_STORAGE, key);
    }
  } catch {
    // private mode / disabled storage
  }
}

export function readSelectedScanJobId(): string | null {
  try {
    const id = sessionStorage.getItem(SCAN_SELECTED_JOB_STORAGE);
    return id && id.length > 0 ? id : null;
  } catch {
    return null;
  }
}

export function writeSelectedScanJobId(jobId: string | null): void {
  try {
    if (!jobId) {
      sessionStorage.removeItem(SCAN_SELECTED_JOB_STORAGE);
    } else {
      sessionStorage.setItem(SCAN_SELECTED_JOB_STORAGE, jobId);
    }
  } catch {
    // ignore
  }
}
