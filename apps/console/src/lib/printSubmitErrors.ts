import { OtpError } from "@open-twain-print/sdk";

/** 明确未被受理（含 device.busy 的 409）：可清空待核对键。 */
export function shouldClearPendingOnPrintError(err: unknown): boolean {
  if (err instanceof TypeError) return false;
  if (!(err instanceof OtpError)) return false;
  if (err.status >= 500) return false;
  if (err.code === "idempotency.conflict") return false;
  if (err.code === "device.busy") return true;
  if (err.status >= 400 && err.status < 500) return true;
  return false;
}
