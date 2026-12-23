import { afterEach, describe, expect, it, vi } from "vitest";
import { INTERNAL_HTTP_TIMEOUT_MS, withDeadline } from "./internal-fetch.js";

describe("withDeadline", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("aborts when async work never settles", async () => {
    vi.useFakeTimers();
    const pending = withDeadline(
      (signal) =>
        new Promise<string>((_resolve, reject) => {
          signal.addEventListener("abort", () => {
            reject(new DOMException("aborted", "AbortError"));
          });
        }),
      INTERNAL_HTTP_TIMEOUT_MS,
    );
    const assertion = expect(pending).rejects.toBeDefined();
    await vi.advanceTimersByTimeAsync(INTERNAL_HTTP_TIMEOUT_MS + 1);
    await assertion;
  });

  it("keeps timer active until JSON parse completes", async () => {
    vi.useFakeTimers();
    let jsonStarted = false;
    const pending = withDeadline(
      async () => {
        const response = new Response(
          new ReadableStream({
            start(controller) {
              controller.enqueue(new TextEncoder().encode("{\"ok\":true"));
            },
          }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
        jsonStarted = true;
        return response.json();
      },
      INTERNAL_HTTP_TIMEOUT_MS,
    );
    const assertion = expect(pending).rejects.toBeDefined();
    await vi.advanceTimersByTimeAsync(INTERNAL_HTTP_TIMEOUT_MS + 1);
    expect(jsonStarted).toBe(true);
    await assertion;
  });

  it("propagates external abort", async () => {
    const controller = new AbortController();
    const pending = withDeadline(
      (signal) =>
        new Promise<void>((_resolve, reject) => {
          signal.addEventListener("abort", () => {
            reject(new DOMException("aborted", "AbortError"));
          });
        }),
      INTERNAL_HTTP_TIMEOUT_MS,
      controller.signal,
    );
    controller.abort();
    await expect(pending).rejects.toBeDefined();
  });
});
