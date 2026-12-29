import { OtpError } from "@open-twain-print/sdk";

const API_CODE_ZH: Record<string, string> = {
  "device.busy": "设备忙，请稍后再试",
  "device.offline": "设备离线，请检查连接后刷新设备",
  "device.paperJam": "设备卡纸，请清除卡纸后重试",
  "device.outOfPaper": "设备缺纸，请放入纸张后重试",
  "device.notFound": "找不到设备，请刷新设备列表后重新选择",
  "device.capabilityMismatch": "当前设备不支持所选参数，请刷新设备并检查设置",
  "device.discoveryOnly": "此设备仅供查看，无法提交作业",
  "scan.noPagesKept": "开启空白页过滤后没有收到图像，请检查进纸情况或关闭过滤后再试",
  "scan.failed": "扫描失败，请检查设备后重试",
  "validation.invalidRequest": "提交的参数无效，请检查设置",
};

export function apiErrorLabel(code: string): string | undefined {
  return Object.hasOwn(API_CODE_ZH, code) ? API_CODE_ZH[code] : undefined;
}

export function formatUserError(err: unknown): string {
  if (err instanceof OtpError) {
    const localized = apiErrorLabel(err.code);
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
    const localized = e?.code && apiErrorLabel(e.code);
    if (localized) return localized;
    if (e?.message) return e.message;
    if (e?.code) return `错误：${e.code}`;
  }
  return fallback;
}
