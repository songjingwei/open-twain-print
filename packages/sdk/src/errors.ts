import type { ApiErrorBody } from "./types.js";

export class OtpError extends Error {
  readonly status: number;
  readonly code: string;

  constructor(status: number, code: string, message: string) {
    super(message);
    this.name = "OtpError";
    this.status = status;
    this.code = code;
  }

  static async fromResponse(response: Response): Promise<OtpError> {
    let code = `http.${response.status}`;
    let message = response.statusText || "Request failed";
    try {
      const body = (await response.json()) as ApiErrorBody;
      if (body?.error?.code) {
        code = body.error.code;
        message = body.error.message ?? message;
      }
    } catch {
      // ignore malformed JSON
    }
    return new OtpError(response.status, code, message);
  }

  isUnauthorized(): boolean {
    return (
      this.status === 401 ||
      this.status === 403 ||
      this.code === "auth.missing" ||
      this.code === "auth.forbidden"
    );
  }
}
