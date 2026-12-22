export function formatUserError(err: unknown): string {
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
    if (e?.message) return e.message;
    if (e?.code) return `错误：${e.code}`;
  }
  return fallback;
}
