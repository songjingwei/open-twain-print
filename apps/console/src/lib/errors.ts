import { OtpError } from "@open-twain-print/sdk";

const API_CODE_ZH: Record<string, string> = {
  "device.busy": "设备忙，请稍后再试",
};

export function formatUserError(err: unknown): string {
  if (err instanceof OtpError) {
    const localized = API_CODE_ZH[err.code];
    if (localized) return localized;
    if (err.message) return err.message;
  }
  if (err instanceof Error) {
    return err.message;
  }
  if (typeof err === "object" && err !== null && "message" in err) {
    return String((err as { message: unknown }).message);
  }
  return "操作失败，请稍后重试";
}

export function apiErrorMessage(body: unknown, fallback: string): string {
  if (typeof body === "object" && body !== null && "error" in body) {
    const e = (body as { error?: { code?: string; message?: string } }).error;
    if (e?.code && API_CODE_ZH[e.code]) return API_CODE_ZH[e.code]!;
    if (e?.message) return e.message;
    if (e?.code) return `错误：${e.code}`;
  }
  return fallback;
}
